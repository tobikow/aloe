import XCTest
@testable import PCRemote

final class PCTests: XCTestCase {
    private let key = "rAbC_-0123456789abcdef"

    func testLink() throws {
        let pc = try XCTUnwrap(PC(link: " http://192.168.0.10:7010/#\(key)\n"))
        XCTAssertEqual(pc.hosts, ["192.168.0.10"])
        XCTAssertEqual(pc.port, 7010)
        XCTAssertEqual(pc.key, key)
        XCTAssertEqual(PC(link: pc.link), pc)
        XCTAssertNotNil(PC(link: "http://My-PC.local:7010/#\(key)"))
    }

    func testOtherLinks() {
        for link in ["", "hello", "https://192.168.0.10:7010/#\(key)", "http://192.168.0.10:7010/",
                     "http://192.168.0.10:7010/#short", "http://8.8.8.8:7010/#\(key)", "http://example.com/#\(key)",
                     "http://172.32.0.1/#\(key)", "http://192.168.0.1.evil.com/#\(key)", "http://evil.com.local/#\(key)",
                     "http://192.168.0.300/#\(key)", "http://192.168.0.10@8.8.8.8/#\(key)"] {
            XCTAssertNil(PC(link: link), link)
        }
    }

    func testAddressThatWorkedComesFirst() throws {
        var pc = try XCTUnwrap(PC(link: "http://192.168.0.10:7010/#\(key)"))
        pc.found(at: "192.168.0.10", name: "ALOES")
        XCTAssertEqual(pc.hosts, ["192.168.0.10", "aloes.local"])
        pc.found(at: "aloes.local", name: "ALOES")
        XCTAssertEqual(pc.hosts, ["aloes.local", "192.168.0.10"])
        XCTAssertEqual(pc.name, "ALOES")
        pc.found(at: "aloes.local", name: "not a host name")
        XCTAssertEqual(pc.hosts, ["aloes.local", "192.168.0.10"])
    }

    func testFileNamesInAddresses() {
        XCTAssertEqual(PCClient.encode("a+b &=#?/żó.jpg"), "a%2Bb%20%26%3D%23%3F%2F%C5%BC%C3%B3.jpg")
        XCTAssertEqual(PCClient.encode("o\u{301}"), "%C3%B3")
    }

    func testInputIsPutTogether() {
        var queue: [InputEvent] = []
        for event: InputEvent in [.move(1, 2), .move(3, -5), .down("left"), .up("left"), .text("a"), .text("ż"),
                                  .key("enter"), .key("enter"), .scroll(0, 4), .scroll(1, 4), .move(1, 1)] {
            AppModel.add(event, to: &queue)
        }
        XCTAssertEqual(queue, [.move(4, -3), .down("left"), .up("left"), .text("aż"), .key("enter"), .key("enter"),
                               .scroll(1, 8), .move(1, 1)])
    }
}
