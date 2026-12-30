#if DEBUG
import SwiftUI

/// Lets the UI tests open a share sheet without depending on another app.
struct ShareSheetForTests: ViewModifier {
    @State private var shown = !ShareSheetForTests.items.isEmpty

    func body(content: Content) -> some View {
        content.sheet(isPresented: $shown) { ActivityView(items: ShareSheetForTests.items) }
    }

    private static let items: [Any] = {
        let arguments = ProcessInfo.processInfo.arguments
        if arguments.contains("--share-link") {
            return [URL(string: "https://example.com/a?b=c")!]
        }
        guard arguments.contains("--share-file") else { return [] }
        return ["żółw 1+1.txt", "two.bin"].map { name in
            let file = FileManager.default.temporaryDirectory.appendingPathComponent(name)
            try! Data(repeating: 65, count: 300_000).write(to: file)
            return file
        }
    }()

    private struct ActivityView: UIViewControllerRepresentable {
        let items: [Any]

        func makeUIViewController(context: Context) -> UIActivityViewController {
            UIActivityViewController(activityItems: items, applicationActivities: nil)
        }

        func updateUIViewController(_ controller: UIActivityViewController, context: Context) {}
    }
}
#endif
