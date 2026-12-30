import SwiftUI

struct ShareView: View {
    @ObservedObject var model: ShareModel
    let close: () -> Void

    @State private var link = ""

    var body: some View {
        NavigationStack {
            VStack(spacing: 20) {
                content
                Spacer()
            }
            .padding(24)
            .frame(maxWidth: .infinity)
            .background(Color("Ground"))
            .navigationTitle("Send to PC")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("Close", action: close)
                }
            }
        }
        .task { await model.start() }
        .task(id: model.state) {
            guard case .done = model.state else { return }
            try? await Task.sleep(nanoseconds: 1_200_000_000)
            if !Task.isCancelled {
                close()
            }
        }
    }

    @ViewBuilder private var content: some View {
        switch model.state {
        case .notConnected:
            Text("Connect aloè to your PC first. If it already is, paste the link from its Send tab.")
                .multilineTextAlignment(.center)
            TextField("http://…", text: $link)
                .textFieldStyle(.roundedBorder)
                .textInputAutocapitalization(.never)
                .autocorrectionDisabled()
            Button("Connect") { Task { await model.connect(link) } }
                .buttonStyle(LeafButtonStyle())
                .disabled(link.isEmpty)
        case .working(let title, let part):
            Text(title)
            if let part {
                ProgressView(value: part)
            } else {
                ProgressView()
            }
        case .link(let url):
            Text(url.absoluteString)
                .font(.footnote)
                .foregroundStyle(.secondary)
                .lineLimit(3)
            Button {
                Task { await model.open(url) }
            } label: {
                Text("Open on the PC")
            }
            .buttonStyle(LeafButtonStyle())
            .accessibilityIdentifier("open")
            Button {
                Task { await model.copy(url.absoluteString) }
            } label: {
                Text("Copy on the PC")
            }
            .buttonStyle(LeafButtonStyle(quiet: true))
        case .done(let text):
            Image(systemName: "checkmark.circle.fill")
                .font(.system(size: 48))
                .foregroundStyle(.green)
                .accessibilityHidden(true)
            Text(text)
                .accessibilityIdentifier("done")
        case .failed(let reason):
            Text(reason)
                .multilineTextAlignment(.center)
                .foregroundStyle(.red)
                .accessibilityIdentifier("failed")
        }
    }
}
