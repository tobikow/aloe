# Security

## Report a problem

Please do not open a public issue. Use the [private form](https://github.com/tobikow/aloe/security/advisories/new), which only the maintainer can read. Describe what can happen, how to repeat it, and which version you use.

aloè is made by one person in their free time. You get an answer as soon as possible, but there is no guaranteed time. Please give a fix a chance before you publish details. You will be named in the release notes if you like.

## Supported versions

Only the [latest release](https://github.com/tobikow/aloe/releases/latest) gets fixes.

## Good to know

These things are known:

- `Connect iPhone` is not encrypted. It is meant for your own network and off by default. Whoever has the code can do what is turned on there.
- Anyone on your network can start an AirPlay session, unless `Require PIN` is on.
- The installer has no digital signature. Every release has files with SHA-256 checksums, and GitHub attests where the files come from: `gh attestation verify aloe-Setup-x64.exe --repo tobikow/aloe`.

Ways around these limits are worth a report, for example reaching `Connect iPhone` without the code or from outside the local network.

Report problems in NekoDrop, Bonjour or other separate programs to their makers.
