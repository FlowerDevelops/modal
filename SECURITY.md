# Security policy

## Supported versions

Only the **latest release** of Modal receives security fixes. Please update first and check that the problem still
exists in the latest version before reporting.

| Version | Supported |
| --- | --- |
| Latest release | Yes |
| Older releases | No |

## Reporting a vulnerability

Please **do not** open a public issue, pull request or discussion for a security problem.

Report it privately through GitHub: open the repository's **Security** tab and choose **Report a vulnerability**
(GitHub private vulnerability reporting / Security Advisories). Include:

- the affected version and operating system;
- a description of the issue and its impact;
- steps to reproduce or a proof of concept;
- a suggested fix, if you have one.

## Response timeline

- **Acknowledgement** within 3 working days.
- **Initial assessment** within 7 days, including whether the report is accepted.
- **Fix**: critical and high-severity issues are targeted within 30 days; lower-severity issues in a following release.
- You are kept informed through the advisory and, if you wish, credited in it once a fix is released.

Please allow reasonable time for a fix before any public disclosure.

## Scope

In scope:

- **Launcher code**: `src/Modal`, `src/Modal.Core`, `src/Modal.UI` and the installer (`src/Modal.Installer`).
- **Authentication and token handling**: Microsoft sign-in, token storage and encryption, `accounts.json`.
- **Downloads and integrity**: game files, libraries, Java runtimes, loader installers, hash checks, archive extraction
  (for example zip-slip), path handling, the installer and updates.
- **Mod sources**: how Modal talks to Modrinth and CurseForge and installs what they return (mods, modpacks, resource
  packs, shaders, data packs and worlds).

Out of scope:

- Vulnerabilities in Minecraft itself, in third-party mods or modpacks, or in the services of Mojang, Microsoft,
  Modrinth, CurseForge or Discord. Please report those to their owners.
- Antivirus false positives caused by unsigned binaries.
- Issues that need an already compromised machine or account.
