import PhotosUI
import SwiftUI

struct SendView: View {
    @EnvironmentObject private var model: AppModel
    @State private var photos: [PhotosPickerItem] = []
    @State private var choosingFiles = false

    var body: some View {
        NavigationStack {
            List {
                if case .failed(let error) = model.connection {
                    Section {
                        Text(error.localizedDescription)
                        Button("Check again") { model.refresh() }
                    }
                }
                clipboard.listRowBackground(Color("Ground"))
                files.listRowBackground(Color("Ground"))
                connection.listRowBackground(Color("Ground"))
            }
            .listStyle(.plain)
            .scrollContentBackground(.hidden)
            .background(Color("Ground"))
            .navigationTitle("Send")
        }
        .onChange(of: photos) { chosen in
            guard !chosen.isEmpty else { return }
            photos = []
            chosen.forEach(send)
        }
        .fileImporter(isPresented: $choosingFiles, allowedContentTypes: [.item], allowsMultipleSelection: true) { result in
            ((try? result.get()) ?? []).forEach(send)
        }
    }

    private var clipboard: some View {
        Section {
            HStack {
                Text("Send to the PC")
                Spacer()
                // Reads the clipboard without a question from iOS each time.
                PasteButton(payloadType: String.self) { texts in
                    let text = texts.joined(separator: "\n")
                    Task { @MainActor in model.sendClipboard(text) }
                }
            }
            Button("Get from the PC") { model.fetchClipboard() }
                .accessibilityIdentifier("fetch")
        } header: {
            Text("Clipboard")
        }
    }

    private var files: some View {
        Section {
            PhotosPicker(selection: $photos, matching: .any(of: [.images, .videos])) {
                Label("Choose photos", systemImage: "photo.on.rectangle")
            }
            Button {
                choosingFiles = true
            } label: {
                Label("Choose files", systemImage: "folder")
            }
            ForEach(model.uploads) { UploadRow(upload: $0) }
        } header: {
            Text("Photos and files")
        } footer: {
            Text("In other apps, choose Share and then aloè.")
                .font(.footnote)
                .foregroundStyle(.secondary)
        }
    }

    private var connection: some View {
        Section {
            if PCStore.group == nil {
                Button("Copy link for the share menu") {
                    UIPasteboard.general.string = model.pc?.link
                }
            }
            Button("Disconnect", role: .destructive) { model.forget() }
                .accessibilityIdentifier("disconnect")
        } header: {
            Text(model.pc?.name ?? "")
        } footer: {
            if PCStore.group == nil {
                Text("The share menu asks for this link once, because this copy of the app cannot pass it on.")
                    .font(.footnote)
                    .foregroundStyle(.secondary)
            }
        }
    }

    private func send(_ photo: PhotosPickerItem) {
        model.upload(String(localized: "Photo or video"), load: {
            guard let picked = try await photo.loadTransferable(type: PickedFile.self) else {
                throw CocoaError(.fileReadUnknown)
            }
            return picked.url
        }, finished: { TemporaryFile.remove($0) })
    }

    private func send(_ file: URL) {
        // Until it is sent.
        let scoped = file.startAccessingSecurityScopedResource()
        model.upload(file.lastPathComponent, load: { file }, finished: { _ in
            if scoped {
                file.stopAccessingSecurityScopedResource()
            }
        })
    }
}

private struct UploadRow: View {
    let upload: Upload

    var body: some View {
        HStack {
            Text(upload.name)
                .lineLimit(1)
                .truncationMode(.middle)
            Spacer()
            switch upload.state {
            case .waiting:
                Text("Waiting")
                    .foregroundStyle(.secondary)
            case .sending(let part):
                ProgressView(value: part)
                    .frame(width: 80)
            case .done:
                Image(systemName: "checkmark.circle.fill")
                    .foregroundStyle(.green)
                    .accessibilityLabel(Text("Sent"))
            case .failed(let reason):
                Text(reason)
                    .font(.footnote)
                    .foregroundStyle(.red)
                    .multilineTextAlignment(.trailing)
            }
        }
    }
}

private struct PickedFile: Transferable {
    let url: URL

    static var transferRepresentation: some TransferRepresentation {
        FileRepresentation(importedContentType: .movie) { try PickedFile(url: TemporaryFile.copy($0.file)) }
        FileRepresentation(importedContentType: .image) { try PickedFile(url: TemporaryFile.copy($0.file)) }
    }
}
