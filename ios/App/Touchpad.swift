import SwiftUI

/// One finger moves, a tap clicks, two fingers scroll, a tap with two is a
/// right click. Touching again right after a tap and moving drags.
struct Touchpad: UIViewRepresentable {
    let send: (InputEvent) -> Void

    func makeUIView(context: Context) -> TouchpadView { TouchpadView() }

    func updateUIView(_ view: TouchpadView, context: Context) { view.send = send }
}

final class TouchpadView: UIView {
    var send: (InputEvent) -> Void = { _ in }

    private static let tapTravel: CGFloat = 8
    private static let tapTime: TimeInterval = 0.35
    private static let dragPause: TimeInterval = 0.3

    private var active = Set<UITouch>()
    private var fingers = 0
    private var travel: CGFloat = 0
    private var began: TimeInterval = 0
    private var lastTap = -TimeInterval.infinity
    private var mayDrag = false
    private var dragging = false
    // What is left of movements smaller than a whole step.
    private var rest = CGPoint.zero
    private let feedback = UIImpactFeedbackGenerator(style: .light)

    override init(frame: CGRect) {
        super.init(frame: frame)
        isMultipleTouchEnabled = true
        isAccessibilityElement = true
        accessibilityTraits = .allowsDirectInteraction
        accessibilityLabel = String(localized: "Touchpad")
        accessibilityIdentifier = "touchpad"
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError() }

    override func touchesBegan(_ touches: Set<UITouch>, with event: UIEvent?) {
        if active.isEmpty {
            fingers = 0
            travel = 0
            rest = .zero
            began = touches.first!.timestamp
            mayDrag = began - lastTap < TouchpadView.dragPause
            feedback.prepare()
        }
        active.formUnion(touches)
        fingers = max(fingers, active.count)
    }

    override func touchesMoved(_ touches: Set<UITouch>, with event: UIEvent?) {
        var dx: CGFloat = 0
        var dy: CGFloat = 0
        for touch in touches {
            let now = touch.location(in: self)
            let before = touch.previousLocation(in: self)
            dx += now.x - before.x
            dy += now.y - before.y
        }
        travel += abs(dx) + abs(dy)
        guard travel >= TouchpadView.tapTravel else { return }

        if mayDrag && fingers == 1 && !dragging {
            dragging = true
            send(.down("left"))
        }
        let scroll = fingers > 1 && !dragging
        // Fast movements go further. Two fingers report the same one twice.
        let scale = scroll ? 2 : 1.2 + min(2.5, hypot(dx, dy) / 8)
        rest.x += dx * scale
        rest.y += dy * scale
        let x = rest.x.rounded(.towardZero)
        let y = rest.y.rounded(.towardZero)
        if x != 0 || y != 0 {
            rest.x -= x
            rest.y -= y
            send(scroll ? .scroll(Int(x), Int(y)) : .move(Int(x), Int(y)))
        }
    }

    override func touchesEnded(_ touches: Set<UITouch>, with event: UIEvent?) {
        active.subtract(touches)
        guard active.isEmpty else { return }
        let end = touches.first!.timestamp
        if dragging {
            release()
        } else if travel < TouchpadView.tapTravel && end - began < TouchpadView.tapTime {
            let button = fingers > 1 ? "right" : "left"
            send(.down(button))
            send(.up(button))
            feedback.impactOccurred()
            if fingers == 1 {
                lastTap = end
            }
        }
    }

    override func touchesCancelled(_ touches: Set<UITouch>, with event: UIEvent?) {
        active.subtract(touches)
        if active.isEmpty && dragging {
            release()
        }
    }

    private func release() {
        dragging = false
        send(.up("left"))
    }
}

/// Shows the keyboard and passes on every key as it is pressed.
struct KeyCapture: UIViewRepresentable {
    let active: Bool
    let send: (InputEvent) -> Void

    func makeUIView(context: Context) -> KeyCaptureView { KeyCaptureView() }

    func updateUIView(_ view: KeyCaptureView, context: Context) {
        view.send = send
        let active = active
        guard active != view.isFirstResponder else { return }
        // Not during an update of the views.
        DispatchQueue.main.async {
            _ = active ? view.becomeFirstResponder() : view.resignFirstResponder()
        }
    }
}

final class KeyCaptureView: UIView, UIKeyInput {
    var send: (InputEvent) -> Void = { _ in }

    var autocorrectionType = UITextAutocorrectionType.no
    var autocapitalizationType = UITextAutocapitalizationType.none
    var spellCheckingType = UITextSpellCheckingType.no
    var smartQuotesType = UITextSmartQuotesType.no
    var smartDashesType = UITextSmartDashesType.no

    override var canBecomeFirstResponder: Bool { true }

    // Otherwise the delete key would do nothing.
    var hasText: Bool { true }

    func insertText(_ text: String) {
        switch text {
        case "\n": send(.key("enter"))
        case "\t": send(.key("tab"))
        default: send(.text(text))
        }
    }

    func deleteBackward() { send(.key("backspace")) }
}
