## WireSock UI 0.3.16

WireSock UI now supports AmneziaWG 3.x settings and variable keepalive intervals from WireSock Secure Connect 3.10.1. Before switching tunnels, it checks whether the installed SDK supports the requested settings in the selected adapter mode.

### What’s new

- Set `PersistentKeepalive = 25-35` in `[Peer]` to let the SDK choose a fresh interval between 25 and 35 seconds each time it restarts the timer. A single number still sets a fixed interval.
- Configure header protection, content padding, handshake attempts, timers, random trailers and cookies in `[Interface]`. The editor flags invalid values as you type.
- WireSock UI checks padding, burst sizes and protocol imitation domains before switching profiles. It also detects empty assignments and characters that can cause the Windows SDK to stop reading a file early.
- New profiles leave the optional preshared key and sample SOCKS5 proxy commented out.

### Check existing profiles

If you used an older template, remove or comment out any unused `PresharedKey =` line and sample `#@ws:Socks5Proxy` settings. Secure Connect 3.10.1 refuses a tunnel if its configured proxy cannot be resolved. For `H1` through `H4`, use `0` or `0-0` for a default header value. A blank assignment is invalid even if a later line replaces it.

See the [profile settings and examples](https://github.com/wiresock/WireSockUI/blob/release-v0.3.16/README.md#secure-connect-3101-profiles) for the complete rules.

### Install or upgrade

1. Install the matching-architecture [WireSock Secure Connect CLI/SDK](https://www.wiresock.net/). Use version 3.10.1 or later for the new settings.
2. Choose the MSI for your system below. The `uwp` packages include notifications and update checks.
3. Verify the MSI against its `.sha256` file, close WireSock UI and run the installer as an administrator. It upgrades an existing installation in place.

| System | Package |
| --- | --- |
| Windows 7 SP1, x86 or x64 | Matching `no-uwp` MSI |
| Windows 8.1 or later, x86 or x64 | Matching `uwp` or `no-uwp` MSI |
| Windows 11 on Arm | `win-arm64-uwp` or `win-arm64-no-uwp` |

> [!IMPORTANT]
> The MSIs and their application modules are unsigned. Windows may display **Unknown publisher**. Each installer comes with validation metadata, an SPDX software bill of materials and SHA-256 checksums. GitHub provenance attestations are available for the release assets.

[Full changelog from 0.3.13 to 0.3.16](https://github.com/wiresock/WireSockUI/compare/release-v0.3.13...release-v0.3.16)
