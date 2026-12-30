import AVFoundation
import SwiftUI

struct ScannerView: View {
    let found: (String) -> Void

    @Environment(\.dismiss) private var dismiss
    @State private var allowed: Bool?

    var body: some View {
        NavigationStack {
            Group {
                if allowed == true {
                    CameraView(found: found)
                        .ignoresSafeArea()
                } else if allowed == false {
                    Text("The camera is not available. Allow it in Settings, or paste the link instead.")
                        .multilineTextAlignment(.center)
                        .padding(32)
                } else {
                    Color.black
                }
            }
            .navigationTitle("Scan code")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("Cancel") { dismiss() }
                }
            }
        }
        .task {
            let granted = await AVCaptureDevice.requestAccess(for: .video)
            allowed = granted && AVCaptureDevice.default(for: .video) != nil
        }
    }
}

private struct CameraView: UIViewRepresentable {
    let found: (String) -> Void

    func makeUIView(context: Context) -> CameraPreview { CameraPreview(found: found) }

    func updateUIView(_ view: CameraPreview, context: Context) {}

    static func dismantleUIView(_ view: CameraPreview, coordinator: ()) { view.stop() }
}

private final class CameraPreview: UIView, AVCaptureMetadataOutputObjectsDelegate {
    private let session = AVCaptureSession()
    // Starting the camera blocks for a moment.
    private let worker = DispatchQueue(label: "camera")
    private var found: ((String) -> Void)?

    override class var layerClass: AnyClass { AVCaptureVideoPreviewLayer.self }

    init(found: @escaping (String) -> Void) {
        self.found = found
        super.init(frame: .zero)
        backgroundColor = .black
        let output = AVCaptureMetadataOutput()
        guard let camera = AVCaptureDevice.default(for: .video),
              let input = try? AVCaptureDeviceInput(device: camera),
              session.canAddInput(input), session.canAddOutput(output) else { return }
        session.addInput(input)
        session.addOutput(output)
        output.setMetadataObjectsDelegate(self, queue: .main)
        output.metadataObjectTypes = [.qr]
        let preview = layer as! AVCaptureVideoPreviewLayer
        preview.session = session
        preview.videoGravity = .resizeAspectFill
        worker.async { [session] in session.startRunning() }
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError() }

    func stop() {
        worker.async { [session] in session.stopRunning() }
    }

    func metadataOutput(_ output: AVCaptureMetadataOutput, didOutput objects: [AVMetadataObject],
                        from connection: AVCaptureConnection) {
        // Other codes may be in view; only one of ours ends the search.
        let texts = objects.compactMap { ($0 as? AVMetadataMachineReadableCodeObject)?.stringValue }
        guard let report = found, let text = texts.first(where: { PC(link: $0) != nil }) else { return }
        found = nil
        UINotificationFeedbackGenerator().notificationOccurred(.success)
        report(text)
    }
}
