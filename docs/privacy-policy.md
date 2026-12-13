# Privacy Policy

Effective date: 2026-07-08

This Privacy Policy applies to Hakonexa - WSL Containers Manager (the "App"), distributed through Microsoft Store.

## Information we collect

The App does not collect, store, or transmit personal information to our servers.

The App runs locally on your Windows device and uses the installed WSL / WSL Containers tools (`wsl`, `wslc`) and local WSL configuration files (such as `.wslconfig`) to manage containers, images, volumes, networks, and related settings. The data used for these operations remains on your device unless you explicitly choose to use a separate external service or command.

## Local data processed by the App

To provide its features, the App may read and display information that is already available locally on your machine, such as:

- container, image, volume, and network names and status
- WSL integration status
- WSL resource limit settings

This information is used only to present and manage your local WSL containers and related settings.

The embedded shell terminal also processes command input and output locally using
WebView2 with packaged offline assets and a private browser profile. The App does
not save terminal contents or command history. Commands you run may access external
services, and the shell may save its own history inside the container. Clipboard
copy is user-initiated; pasting into the terminal requires confirmation.

## Information sharing

We do not sell, rent, or share personal information with third parties.

The App does not include third-party analytics, advertising, or tracking SDKs.

## Data storage and security

Because the App does not transmit personal data to our servers, no personal data is stored by us. Local data is stored on your device and handled according to your operating system and device security settings.

## Microsoft Store and platform data

Microsoft Store may process standard transaction and diagnostic data in accordance with Microsoft’s privacy policies. This App itself does not collect personal data directly.

## Children’s privacy

The App is not intended for children under 13 and does not knowingly collect personal information from them.

## Changes to this Privacy Policy

We may update this Privacy Policy from time to time. Any changes will be reflected in this document.

## Contact

If you have questions about this Privacy Policy, please contact us through the GitHub repository issues page:

https://github.com/runceel/wsl-containers-desktop/issues
