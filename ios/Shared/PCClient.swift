import Foundation

enum PCError: LocalizedError, Equatable {
    case offline
    case wrongKey
    case remoteOff
    case refused(String)

    var errorDescription: String? {
        switch self {
        case .offline: return String(localized: "The PC does not answer. Is it on, and are both on the same Wi-Fi?")
        case .wrongKey: return String(localized: "The code is no longer valid. Scan it again on the PC.")
        case .remoteOff: return String(localized: "Remote control is turned off on the PC.")
        case .refused(let reason): return reason
        }
    }
}

/// One action of the remote control, in the form the PC expects.
struct InputEvent: Encodable, Equatable {
    var t: String
    var v: String?
    var x: Int?
    var y: Int?

    static func move(_ x: Int, _ y: Int) -> InputEvent { InputEvent(t: "move", x: x, y: y) }
    static func scroll(_ x: Int, _ y: Int) -> InputEvent { InputEvent(t: "scroll", x: x, y: y) }
    static func down(_ button: String) -> InputEvent { InputEvent(t: "down", v: button) }
    static func up(_ button: String) -> InputEvent { InputEvent(t: "up", v: button) }
    static func key(_ name: String) -> InputEvent { InputEvent(t: "key", v: name) }
    static func text(_ text: String) -> InputEvent { InputEvent(t: "text", v: text) }
}

/// Talks to PhoneServer.cs on the PC.
struct PCClient {
    let pc: PC

    private struct Status: Decodable {
        let name: String
        let remote: Bool
    }

    private struct Problem: Decodable {
        let error: String
    }

    private static let session: URLSession = {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.timeoutIntervalForRequest = 30
        // The PC is on this network; a proxy would not find it.
        configuration.connectionProxyDictionary = [:]
        return URLSession(configuration: configuration)
    }()

    /// Tries the known addresses in turn. Returns the PC with the one that
    /// works in front, and whether it lets the phone control it.
    func find() async throws -> (pc: PC, remote: Bool) {
        for host in pc.hosts {
            do {
                var request = makeRequest("GET", "status", host: host)
                request.timeoutInterval = 4
                let data = try await send(request)
                let status = try JSONDecoder().decode(Status.self, from: data)
                var found = pc
                found.found(at: host, name: status.name)
                return (found, status.remote)
            } catch PCError.offline {
                continue
            } catch is DecodingError {
                // Something else has this address now.
                continue
            }
        }
        throw PCError.offline
    }

    func clipboard() async throws -> String {
        let data = try await send(makeRequest("GET", "clipboard"))
        return String(decoding: data, as: UTF8.self)
    }

    func setClipboard(_ text: String) async throws {
        try await post("clipboard", Data(text.utf8), type: "text/plain; charset=utf-8")
    }

    func open(_ link: URL) async throws {
        try await post("link", Data(link.absoluteString.utf8), type: "text/plain; charset=utf-8")
    }

    func send(_ events: [InputEvent]) async throws {
        let body = try JSONEncoder().encode(events)
        try await post("input", body, type: "application/json")
    }

    func upload(_ file: URL, name: String, progress: @escaping @Sendable (Double) -> Void) async throws {
        var request = makeRequest("POST", "upload", query: "name=" + PCClient.encode(name))
        request.setValue("application/octet-stream", forHTTPHeaderField: "Content-Type")
        do {
            let (data, response) = try await PCClient.session.upload(for: request, fromFile: file,
                                                                     delegate: UploadProgress(progress))
            _ = try PCClient.check(data, response)
        } catch is URLError {
            throw PCError.offline
        }
    }

    /// A plus sign would arrive as a space, and URLComponents leaves it alone.
    /// Apple's file system may keep a letter and its accent apart.
    static func encode(_ value: String) -> String {
        let plain = CharacterSet(charactersIn: "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~")
        return value.precomposedStringWithCanonicalMapping.addingPercentEncoding(withAllowedCharacters: plain) ?? ""
    }

    private func post(_ path: String, _ body: Data, type: String) async throws {
        var request = makeRequest("POST", path)
        request.httpBody = body
        request.setValue(type, forHTTPHeaderField: "Content-Type")
        request.timeoutInterval = 10
        _ = try await send(request)
    }

    private func makeRequest(_ method: String, _ path: String, host: String? = nil, query: String? = nil) -> URLRequest {
        var parts = URLComponents()
        parts.scheme = "http"
        parts.host = host ?? pc.hosts[0]
        parts.port = pc.port
        parts.path = "/api/" + path
        parts.percentEncodedQuery = query
        var request = URLRequest(url: parts.url!)
        request.httpMethod = method
        request.setValue(pc.key, forHTTPHeaderField: "X-Key")
        return request
    }

    private func send(_ request: URLRequest) async throws -> Data {
        do {
            let (data, response) = try await PCClient.session.data(for: request)
            return try PCClient.check(data, response)
        } catch is URLError {
            throw PCError.offline
        }
    }

    private static func check(_ data: Data, _ response: URLResponse) throws -> Data {
        switch (response as? HTTPURLResponse)?.statusCode {
        case 200: return data
        case 401: throw PCError.wrongKey
        case 403: throw PCError.remoteOff
        default:
            let problem = try? JSONDecoder().decode(Problem.self, from: data)
            throw PCError.refused(problem?.error ?? String(localized: "The PC refused this."))
        }
    }
}

private final class UploadProgress: NSObject, URLSessionTaskDelegate {
    private let report: @Sendable (Double) -> Void

    init(_ report: @escaping @Sendable (Double) -> Void) {
        self.report = report
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, didSendBodyData bytesSent: Int64,
                    totalBytesSent: Int64, totalBytesExpectedToSend: Int64) {
        if totalBytesExpectedToSend > 0 {
            report(Double(totalBytesSent) / Double(totalBytesExpectedToSend))
        }
    }
}
