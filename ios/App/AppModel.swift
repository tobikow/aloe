import SwiftUI

struct Upload: Identifiable {
    enum State: Equatable {
        case waiting
        case sending(Double)
        case done
        case failed(String)
    }

    let id = UUID()
    var name: String
    var state = State.waiting
}

@MainActor
final class AppModel: ObservableObject {
    enum Connection: Equatable {
        case checking
        case ready
        case failed(PCError)
    }

    @Published private(set) var pc = PCStore.load()
    @Published private(set) var connection = Connection.checking
    @Published private(set) var remoteAllowed = true
    @Published private(set) var uploads: [Upload] = []
    /// A short message that goes away by itself.
    @Published private(set) var note: String?

    private var noteTimer: Task<Void, Never>?
    private var lastUpload: Task<Void, Never>?
    private var queue: [InputEvent] = []
    private var sendingInput = false

    private var client: PCClient? { pc.map { PCClient(pc: $0) } }

    /// Only a PC that answers is kept.
    func connect(_ link: String) async throws {
        guard let new = PC(link: link) else {
            throw PCError.refused(String(localized: "This is not a code from aloè."))
        }
        let found = try await PCClient(pc: new).find()
        pc = found.pc
        PCStore.save(found.pc)
        remoteAllowed = found.remote
        connection = .ready
    }

    func forget() {
        pc = nil
        PCStore.save(nil)
        uploads = []
        queue = []
    }

    func refresh() {
        guard let client else { return }
        Task {
            do {
                let found = try await client.find()
                // Forgotten or replaced in the meantime.
                guard pc?.key == found.pc.key else { return }
                if pc != found.pc {
                    pc = found.pc
                    PCStore.save(found.pc)
                }
                remoteAllowed = found.remote
                connection = .ready
            } catch {
                connection = .failed(error as? PCError ?? .offline)
            }
        }
    }

    private func show(_ text: String) {
        note = text
        noteTimer?.cancel()
        noteTimer = Task {
            try? await Task.sleep(nanoseconds: 3_000_000_000)
            if !Task.isCancelled {
                note = nil
            }
        }
    }

    private func fail(_ error: Error) {
        show(error.localizedDescription)
        guard let error = error as? PCError else { return }
        switch error {
        case .remoteOff: remoteAllowed = false
        case .offline, .wrongKey: connection = .failed(error)
        case .refused: break
        }
    }

    // MARK: Remote control

    /// What happens while a request is on its way is sent together afterwards.
    func input(_ event: InputEvent) {
        AppModel.add(event, to: &queue)
        guard !sendingInput else { return }
        sendingInput = true
        Task {
            while !queue.isEmpty, let client {
                let events = Array(queue.prefix(200))
                queue.removeFirst(events.count)
                do {
                    try await client.send(events)
                } catch {
                    queue = []
                    fail(error)
                }
            }
            sendingInput = false
        }
    }

    nonisolated static func add(_ event: InputEvent, to queue: inout [InputEvent]) {
        guard let last = queue.last, last.t == event.t else {
            queue.append(event)
            return
        }
        switch event.t {
        case "move", "scroll":
            queue[queue.count - 1].x = (last.x ?? 0) + (event.x ?? 0)
            queue[queue.count - 1].y = (last.y ?? 0) + (event.y ?? 0)
        case "text":
            queue[queue.count - 1].v = (last.v ?? "") + (event.v ?? "")
        default:
            queue.append(event)
        }
    }

    // MARK: Clipboard

    func sendClipboard(_ text: String) {
        guard let client else { return }
        Task {
            do {
                try await client.setClipboard(text)
                show(String(localized: "Copied on the PC"))
            } catch {
                fail(error)
            }
        }
    }

    func fetchClipboard() {
        guard let client else { return }
        Task {
            do {
                let text = try await client.clipboard()
                if text.isEmpty {
                    show(String(localized: "There is no text in the PC's clipboard"))
                } else {
                    UIPasteboard.general.string = text
                    show(String(localized: "Copied on this device"))
                }
            } catch {
                fail(error)
            }
        }
    }

    // MARK: Files

    /// Files go one after another. `load` provides the file, and `finished` is
    /// called once it is no longer needed.
    func upload(_ name: String, load: @escaping @MainActor () async throws -> URL,
                finished: @escaping @MainActor (URL) -> Void) {
        let upload = Upload(name: name)
        let id = upload.id
        uploads.insert(upload, at: 0)
        let previous = lastUpload
        lastUpload = Task {
            await previous?.value
            guard let client else { return }
            do {
                let file = try await load()
                defer { finished(file) }
                change(id) {
                    $0.name = file.lastPathComponent
                    $0.state = .sending(0)
                }
                try await client.upload(file, name: file.lastPathComponent) { part in
                    Task { @MainActor [weak self] in self?.report(id, part) }
                }
                change(id) { $0.state = .done }
            } catch {
                change(id) { $0.state = .failed(error.localizedDescription) }
            }
        }
    }

    private func report(_ id: UUID, _ part: Double) {
        change(id) {
            // Reports can arrive after the end.
            if case .sending = $0.state {
                $0.state = .sending(part)
            }
        }
    }

    private func change(_ id: UUID, _ action: (inout Upload) -> Void) {
        if let index = uploads.firstIndex(where: { $0.id == id }) {
            action(&uploads[index])
        }
    }
}
