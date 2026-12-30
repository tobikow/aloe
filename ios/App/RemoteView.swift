import SwiftUI

struct RemoteView: View {
    @EnvironmentObject private var model: AppModel
    @State private var typing = false

    var body: some View {
        VStack(spacing: 12) {
            header
            if case .failed(let error) = model.connection {
                problem(Text(error.localizedDescription))
            } else if !model.remoteAllowed {
                problem(Text("Remote control is off. Turn it on in the Connect iPhone window on the PC."))
            } else {
                controls
            }
        }
        .padding(16)
        .background(Color("Ground"))
        .onAppear { UIApplication.shared.isIdleTimerDisabled = true }
        .onDisappear {
            UIApplication.shared.isIdleTimerDisabled = false
            typing = false
        }
    }

    private var header: some View {
        HStack {
            Circle()
                .fill(model.connection == .ready ? Color.green : Color.secondary)
                .frame(width: 10, height: 10)
                .accessibilityHidden(true)
            Text(model.pc?.name ?? "")
                .font(.headline)
                .lineLimit(1)
            Spacer()
            Button {
                typing.toggle()
            } label: {
                Image(systemName: typing ? "keyboard.chevron.compact.down" : "keyboard")
                    .frame(width: 44, height: 44)
            }
            .accessibilityLabel(Text(typing ? "Hide keyboard" : "Show keyboard"))
            .accessibilityIdentifier("keyboard")
            .disabled(!model.remoteAllowed)
        }
        .background(KeyCapture(active: typing, send: model.input).frame(width: 1, height: 1))
    }

    private func problem(_ text: Text) -> some View {
        VStack(spacing: 16) {
            text.multilineTextAlignment(.center)
            Button("Check again") { model.refresh() }
                .buttonStyle(LeafButtonStyle())
        }
        .padding(24)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .onAppear { typing = false }
    }

    @ViewBuilder private var controls: some View {
        Touchpad(send: model.input)
            .background(Color("Raised"), in: .leaf(26))
            .overlay {
                if !typing {
                    Text("Slide to move, tap to click.\nTwo fingers scroll, a tap with two is a right click.\nTap, then touch again and slide to drag.")
                        .font(.footnote)
                        .multilineTextAlignment(.center)
                        .foregroundStyle(.secondary)
                        .padding()
                        .allowsHitTesting(false)
                        .accessibilityHidden(true)
                }
            }
            .frame(minHeight: 100, maxHeight: .infinity)
        HStack(spacing: 8) {
            key("escape", "Esc")
            key("tab", "Tab")
            key("left", "Left arrow", symbol: "arrow.left")
            key("up", "Up arrow", symbol: "arrow.up")
            key("down", "Down arrow", symbol: "arrow.down")
            key("right", "Right arrow", symbol: "arrow.right")
        }
        if !typing {
            HStack(spacing: 8) {
                key("previous", "Previous", symbol: "backward.fill")
                key("playpause", "Play or pause", symbol: "playpause.fill")
                key("next", "Next", symbol: "forward.fill")
                key("mute", "Mute", symbol: "speaker.slash.fill")
                key("volumedown", "Volume down", symbol: "speaker.minus.fill")
                key("volumeup", "Volume up", symbol: "speaker.plus.fill")
            }
        }
    }

    private func key(_ name: String, _ label: LocalizedStringKey, symbol: String? = nil) -> some View {
        Button {
            model.input(.key(name))
        } label: {
            Group {
                if let symbol {
                    Image(systemName: symbol)
                } else {
                    Text(label)
                }
            }
            .frame(maxWidth: .infinity, minHeight: 48)
            .background(Color("Raised"), in: .leaf(12))
        }
        .accessibilityLabel(Text(label))
        .accessibilityIdentifier("key-\(name)")
    }
}
