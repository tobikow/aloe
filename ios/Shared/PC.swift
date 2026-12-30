import Foundation

/// A PC that runs aloè, as its QR code describes it:
/// http://address:port/#key
struct PC: Codable, Equatable {
    /// The address that worked last comes first.
    private(set) var hosts: [String]
    let port: Int
    let key: String
    private(set) var name: String

    init?(link: String) {
        guard let parts = URLComponents(string: link.trimmingCharacters(in: .whitespacesAndNewlines)),
              parts.scheme?.lowercased() == "http",
              let host = parts.host?.lowercased(), PC.isLocal(host),
              let key = parts.fragment, key.range(of: "^[A-Za-z0-9_-]{22}$", options: .regularExpression) != nil
        else { return nil }
        hosts = [host]
        port = parts.port ?? 80
        self.key = key
        name = host
    }

    var link: String { "http://\(hosts[0]):\(port)/#\(key)" }

    /// Remembers what worked. The name keeps working when the router gives the
    /// PC another address.
    mutating func found(at host: String, name: String) {
        self.name = name
        let local = name.lowercased() + ".local"
        if PC.isLocal(local) && !hosts.contains(local) {
            hosts.append(local)
        }
        hosts.removeAll { $0 == host }
        hosts.insert(host, at: 0)
    }

    /// The key is sent without encryption, so it never leaves the local network.
    static func isLocal(_ host: String) -> Bool {
        if host.hasSuffix(".local") {
            return host.range(of: "^[a-z0-9-]+\\.local$", options: .regularExpression) != nil
        }
        let parts = host.split(separator: ".", omittingEmptySubsequences: false).compactMap { UInt8($0) }
        guard parts.count == 4, host.filter({ $0 == "." }).count == 3 else { return false }
        switch (parts[0], parts[1]) {
        case (10, _), (127, _), (172, 16...31), (192, 168), (169, 254): return true
        default: return false
        }
    }
}

/// Keeps the PC where both the app and the share extension find it.
enum PCStore {
    private static let declaredGroup = "group.io.github.tobikow.pcremote"
    private static let entry = "pc"

    /// Tools that install the app with another Apple ID rename the group, so
    /// the name is also looked up in the profile they add. Nil if there is no
    /// group; then the extension has to be given the link by itself.
    static let group: String? = ([declaredGroup] + groupsInProfile()).first {
        FileManager.default.containerURL(forSecurityApplicationGroupIdentifier: $0) != nil
    }

    private static let defaults: UserDefaults = group.flatMap { UserDefaults(suiteName: $0) } ?? .standard

    static func load() -> PC? {
        defaults.data(forKey: entry).flatMap { try? JSONDecoder().decode(PC.self, from: $0) }
    }

    static func save(_ pc: PC?) {
        defaults.set(pc.flatMap { try? JSONEncoder().encode($0) }, forKey: entry)
    }

    /// The profile is a signed message with a property list inside.
    private static func groupsInProfile() -> [String] {
        guard let file = Bundle.main.url(forResource: "embedded", withExtension: "mobileprovision"),
              let data = try? Data(contentsOf: file),
              let start = data.range(of: Data("<?xml".utf8)),
              let end = data.range(of: Data("</plist>".utf8), in: start.lowerBound..<data.endIndex),
              let plist = try? PropertyListSerialization.propertyList(
                from: data.subdata(in: start.lowerBound..<end.upperBound), format: nil) as? [String: Any],
              let entitlements = plist["Entitlements"] as? [String: Any]
        else { return [] }
        return entitlements["com.apple.security.application-groups"] as? [String] ?? []
    }
}
