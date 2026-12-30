import SwiftUI
import UniformTypeIdentifiers

@MainActor
final class ShareModel: ObservableObject {
    enum State: Equatable {
        case notConnected
        case working(String, Double?)
        /// A link can be opened on the PC or only copied there.
        case link(URL)
        case done(String)
        case failed(String)
    }

    @Published private(set) var state = State.working(String(localized: "Connecting"), nil)

    private let providers: [NSItemProvider]
    private var client: PCClient?

    init(providers: [NSItemProvider]) {
        self.providers = providers
    }

    func start() async {
        guard let pc = PCStore.load() else {
            state = .notConnected
            return
        }
        do {
            let found = try await PCClient(pc: pc).find()
            PCStore.save(found.pc)
            let client = PCClient(pc: found.pc)
            self.client = client
            let files = providers.filter { $0.fileType != nil }
            if files.isEmpty {
                try await sendText(with: client)
            } else {
                try await send(files, with: client)
            }
        } catch PCError.wrongKey {
            // This copy of the link may be older than the app's.
            state = .notConnected
        } catch {
            state = .failed(error.localizedDescription)
        }
    }

    func connect(_ link: String) async {
        guard let pc = PC(link: link) else {
            state = .failed(String(localized: "This is not a code from aloè."))
            return
        }
        PCStore.save(pc)
        await start()
    }

    func open(_ link: URL) async {
        do {
            try await client?.open(link)
            state = .done(String(localized: "Opened on the PC"))
        } catch {
            state = .failed(error.localizedDescription)
        }
    }

    func copy(_ text: String) async {
        do {
            try await client?.setClipboard(text)
            state = .done(String(localized: "Copied on the PC"))
        } catch {
            state = .failed(error.localizedDescription)
        }
    }

    private func send(_ files: [NSItemProvider], with client: PCClient) async throws {
        for (index, provider) in files.enumerated() {
            let count = files.count == 1 ? "" : " \(index + 1)/\(files.count)"
            let title = String(localized: "Sending") + count
            state = .working(title, 0)
            let file = try await provider.loadFile()
            defer { TemporaryFile.remove(file) }
            try await client.upload(file, name: file.lastPathComponent) { part in
                Task { @MainActor [weak self] in self?.report(title, part) }
            }
        }
        state = .done(String(localized: "Saved on the PC"))
    }

    private func report(_ title: String, _ part: Double) {
        // Reports of the previous file can arrive late.
        if case .working(let current, _) = state, current == title {
            state = .working(title, part)
        }
    }

    private func sendText(with client: PCClient) async throws {
        for provider in providers where provider.canLoadObject(ofClass: URL.self) {
            if let url = try await provider.loadURL(), ["http", "https"].contains(url.scheme?.lowercased()) {
                state = .link(url)
                return
            }
        }
        for provider in providers where provider.canLoadObject(ofClass: String.self) {
            if let text = try await provider.loadText(), !text.isEmpty {
                await copy(text)
                return
            }
        }
        state = .failed(String(localized: "There is nothing here that can be sent."))
    }
}

private extension NSItemProvider {
    /// The type to load a file as, or nil for links and plain text.
    var fileType: String? {
        let types = registeredTypeIdentifiers.compactMap { UTType($0) }
        if let media = types.first(where: { $0.conforms(to: .image) || $0.conforms(to: .audiovisualContent) }) {
            return media.identifier
        }
        let isFile = types.contains { $0.conforms(to: .fileURL) }
        if !isFile && types.contains(where: { $0.conforms(to: .url) || $0.conforms(to: .plainText) }) {
            return nil
        }
        let content = types.first { !$0.conforms(to: .url) && $0.conforms(to: .item) }
        return content?.identifier ?? (isFile ? UTType.fileURL.identifier : nil)
    }

    func loadFile() async throws -> URL {
        let type = fileType ?? UTType.data.identifier
        if type == UTType.fileURL.identifier {
            guard let url = try await loadURL() else { throw CocoaError(.fileReadUnknown) }
            let scoped = url.startAccessingSecurityScopedResource()
            defer {
                if scoped {
                    url.stopAccessingSecurityScopedResource()
                }
            }
            return try TemporaryFile.copy(url)
        }
        return try await withCheckedThrowingContinuation { continuation in
            _ = loadFileRepresentation(forTypeIdentifier: type) { url, error in
                do {
                    guard let url else { throw error ?? CocoaError(.fileReadUnknown) }
                    continuation.resume(returning: try TemporaryFile.copy(url))
                } catch {
                    continuation.resume(throwing: error)
                }
            }
        }
    }

    func loadURL() async throws -> URL? {
        try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<URL?, Error>) in
            _ = loadObject(ofClass: URL.self) { url, error in
                if let error {
                    continuation.resume(throwing: error)
                } else {
                    continuation.resume(returning: url)
                }
            }
        }
    }

    func loadText() async throws -> String? {
        try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<String?, Error>) in
            _ = loadObject(ofClass: String.self) { text, error in
                if let error {
                    continuation.resume(throwing: error)
                } else {
                    continuation.resume(returning: text)
                }
            }
        }
    }
}
