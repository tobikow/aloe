import XCTest

/// Runs against the real server: `PhoneLinkTests --serve 7010 <key>` on the
/// same Mac. The workflow then checks what the server received.
final class PCRemoteUITests: XCTestCase {
    private let link = "http://127.0.0.1:7010/#AAAAAAAAAAAAAAAAAAAAAA"
    private let app = XCUIApplication()

    override func setUp() {
        continueAfterFailure = false
    }

    func test1Remote() {
        launch()
        let pad = connect()
        shot("remote")
        pad.coordinate(withNormalizedOffset: CGVector(dx: 0.2, dy: 0.5))
            .press(forDuration: 0.05, thenDragTo: pad.coordinate(withNormalizedOffset: CGVector(dx: 0.8, dy: 0.5)))
        pad.tap()
        pad.twoFingerTap()
        app.buttons["key-volumeup"].tap()

        app.buttons["keyboard"].tap()
        XCTAssertTrue(app.keyboards.firstMatch.waitForExistence(timeout: 10))
        shot("keyboard")
        app.keys["a"].tap()
        app.keys["b"].tap()
        app.buttons["keyboard"].tap()
    }

    func test2Clipboard() {
        launch()
        _ = connect()
        app.tabBars.buttons.element(boundBy: 1).tap()
        app.buttons["fetch"].tap()
        XCTAssertTrue(app.staticTexts["note"].waitForExistence(timeout: 5))
        shot("send")
    }

    func test3ShareFiles() {
        launch()
        _ = connect()
        share("--share-file")
        XCTAssertTrue(app.staticTexts["done"].waitForExistence(timeout: 20))
        shot("share-files")
    }

    func test4ShareLink() {
        launch()
        _ = connect()
        share("--share-link")
        let open = app.buttons["open"]
        XCTAssertTrue(open.waitForExistence(timeout: 20))
        shot("share-link")
        open.tap()
        // The confirmation closes by itself, perhaps before it can be seen
        // here. The workflow checks that the PC got the link.
        let gone = expectation(for: NSPredicate(format: "exists == false"), evaluatedWith: open)
        wait(for: [gone], timeout: 15)
    }

    func test5Disconnect() {
        launch()
        _ = connect()
        app.tabBars.buttons.element(boundBy: 1).tap()
        app.buttons["disconnect"].tap()
        let field = app.textFields["link"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        shot("connect")
        field.tap()
        field.typeText("http://8.8.8.8/#AAAAAAAAAAAAAAAAAAAAAA\n")
        XCTAssertTrue(app.staticTexts["problem"].waitForExistence(timeout: 5))
    }

    private func launch(_ arguments: String...) {
        app.launchArguments = ["-AppleLanguages", "(pl)", "-AppleLocale", "pl_PL"] + arguments
        app.launch()
    }

    /// The tests share what the app remembers, so only the first has to connect.
    private func connect() -> XCUIElement {
        let pad = app.descendants(matching: .any)["touchpad"].firstMatch
        if !pad.waitForExistence(timeout: 5) {
            let field = app.textFields["link"]
            XCTAssertTrue(field.waitForExistence(timeout: 10))
            field.tap()
            field.typeText(link + "\n")
            XCTAssertTrue(pad.waitForExistence(timeout: 15))
        }
        return pad
    }

    /// Opens the share sheet and our entry in it.
    private func share(_ argument: String) {
        launch(argument)
        let entry = app.cells["aloè"].firstMatch
        let found = entry.waitForExistence(timeout: 20)
        shot("sheet" + argument)
        XCTAssertTrue(found)
        entry.tap()
    }

    private func shot(_ name: String) {
        let attachment = XCTAttachment(screenshot: XCUIScreen.main.screenshot())
        attachment.name = name
        attachment.lifetime = .keepAlways
        add(attachment)
    }
}
