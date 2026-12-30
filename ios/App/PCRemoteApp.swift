import SwiftUI

@main
struct PCRemoteApp: App {
    @StateObject private var model = AppModel()
    @Environment(\.scenePhase) private var phase

    var body: some Scene {
        WindowGroup {
            Group {
                if model.pc == nil {
                    ConnectView()
                } else {
                    MainView()
                }
            }
            .environmentObject(model)
        }
        .onChange(of: phase) { phase in
            if phase == .active {
                model.refresh()
            }
        }
    }
}

struct MainView: View {
    @EnvironmentObject private var model: AppModel

    var body: some View {
        TabView {
            RemoteView()
                .tabItem { Label("Remote", systemImage: "computermouse") }
            SendView()
                .tabItem { Label("Send", systemImage: "paperplane") }
        }
        .overlay(alignment: .top) {
            if let note = model.note {
                Text(note)
                    .font(.subheadline)
                    .multilineTextAlignment(.center)
                    .padding(.horizontal, 16)
                    .padding(.vertical, 10)
                    .background(.regularMaterial, in: RoundedRectangle(cornerRadius: 16))
                    .padding()
                    .transition(.opacity)
                    .accessibilityIdentifier("note")
            }
        }
        .animation(.default, value: model.note)
        #if DEBUG
        .modifier(ShareSheetForTests())
        #endif
    }
}
