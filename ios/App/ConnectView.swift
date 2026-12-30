import SwiftUI

struct ConnectView: View {
    @EnvironmentObject private var model: AppModel
    @State private var link = ""
    @State private var problem: String?
    @State private var scanning = false
    @State private var connecting = false

    var body: some View {
        ScrollView {
            ZStack(alignment: .topLeading) {
                Color("Field")
                GeometryReader { area in
                    Image("Plant")
                        .resizable()
                        .scaledToFill()
                        .frame(width: area.size.width * 1.1, height: area.size.height, alignment: .top)
                        .offset(x: area.size.width * 0.1, y: area.size.height * 0.12)
                }
                .accessibilityHidden(true)
                Image("Word")
                    .resizable()
                    .scaledToFit()
                    .frame(width: 128)
                    .padding(.top, 64)
                    .padding(.leading, 24)
                    .accessibilityLabel(Text(verbatim: "aloè"))
            }
            .frame(height: 340)
            .clipped()
            VStack(alignment: .leading, spacing: 14) {
                Text("Connect to your PC")
                    .font(.title.bold())
                Text("In aloè on the PC, open Connect iPhone, turn it on and scan the code.")
                    .foregroundStyle(.secondary)
                Button {
                    scanning = true
                } label: {
                    Label("Scan code", systemImage: "qrcode.viewfinder")
                }
                .buttonStyle(LeafButtonStyle())
                .padding(.top, 8)

                Text("Or paste the link from Copy link:")
                    .font(.footnote)
                    .foregroundStyle(.secondary)
                    .padding(.top, 16)
                TextField("http://…", text: $link)
                    .padding(14)
                    .background(Color("Raised"), in: .leaf(12))
                    .keyboardType(.URL)
                    .textInputAutocapitalization(.never)
                    .autocorrectionDisabled()
                    .submitLabel(.go)
                    .onSubmit { connect(link) }
                    .accessibilityIdentifier("link")
                Button("Connect") { connect(link) }
                    .buttonStyle(LeafButtonStyle(quiet: true))
                    .disabled(link.isEmpty)
                    .accessibilityIdentifier("connect")

                if connecting {
                    ProgressView()
                } else if let problem {
                    Text(problem)
                        .foregroundStyle(.red)
                        .accessibilityIdentifier("problem")
                }
            }
            .padding(24)
            .frame(maxWidth: 480)
            .frame(maxWidth: .infinity)
        }
        .ignoresSafeArea(edges: .top)
        .background(Color("Ground"))
        .disabled(connecting)
        .sheet(isPresented: $scanning) {
            ScannerView { code in
                scanning = false
                connect(code)
            }
        }
    }

    private func connect(_ link: String) {
        connecting = true
        problem = nil
        Task {
            do {
                try await model.connect(link)
            } catch {
                problem = error.localizedDescription
            }
            connecting = false
        }
    }
}
