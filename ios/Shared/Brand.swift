import SwiftUI

extension Shape where Self == UnevenRoundedRectangle {
    /// The shape of a leaf: two round corners and two sharp ones.
    static func leaf(_ round: CGFloat = 16) -> UnevenRoundedRectangle {
        UnevenRoundedRectangle(topLeadingRadius: round, bottomLeadingRadius: 3,
                               bottomTrailingRadius: round, topTrailingRadius: 3)
    }
}

/// The one thing to do on a screen, or with `quiet` one of several.
struct LeafButtonStyle: ButtonStyle {
    var quiet = false
    @Environment(\.isEnabled) private var isEnabled

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .fontWeight(.semibold)
            .frame(maxWidth: .infinity, minHeight: 50)
            .padding(.horizontal, 12)
            .foregroundStyle(quiet ? Color("Accent") : Color("OnAccent"))
            .background(quiet ? Color("Raised") : Color("Accent"), in: .leaf())
            .opacity(!isEnabled ? 0.4 : configuration.isPressed ? 0.6 : 1)
    }
}
