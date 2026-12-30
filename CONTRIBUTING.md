# Contributing

Thank you for helping. Bug reports, ideas, translations and code are all welcome.

## Report a bug or suggest something

Open an [issue](https://github.com/tobikow/aloe/issues/new/choose). Look first whether there already is one, and use one issue per topic. Security problems do not belong there, see [SECURITY.md](SECURITY.md).

For problems with playback or connections, a log helps a lot: start `aloe.exe --debug`, repeat the problem and take the newest file from `%LOCALAPPDATA%\aloe\logs`. It contains names and identifiers of your devices, so read it before you attach it and remove what you do not want to publish.

AirDrop itself comes from [NekoDrop](https://github.com/zheznanohana/nekodrop). Problems with its driver or a Wi-Fi card belong there.

## Change the code

1. For larger changes, open an issue first, so that nobody works in vain.
2. Build the project as described in the [README](README.md#build-from-source). [How it works](docs/how-it-works.md) gives an overview of the receiver.
3. Keep a pull request to one topic, and follow the style of the code around it.
4. Run the tests that fit your change, and try the app on Windows 10 or 11.
5. Update the README when something changes for users.

Some rules that are easy to miss:

- Delete code and files that your change replaces.
- `ApConfig`, `ApStats` and the other structs exist in `AirPlayCore/AirPlayCore.h` and in `AirPlayServer/Native.cs`. Both must be the same, field by field.
- Callbacks from native threads must not block.
- Colors come from the theme, so that light, dark and high contrast all work. The plant and the logo are drawn by `scripts/brand.py`; do not edit them by hand.
- A new component needs a license that is compatible with the GPL-3.0, and an entry in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

The iPhone app is in `ios` and needs a Mac with Xcode and XcodeGen, or the workflow in `.github/workflows/ios.yml` in your fork.

Your contribution is published under the [GPL-3.0](LICENSE), like the rest of aloè. Please follow the [code of conduct](CODE_OF_CONDUCT.md).
