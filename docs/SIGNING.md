# Code signing

Releases are built unsigned today, so Windows SmartScreen says "Windows protected your PC" and shows an unknown
publisher the first time someone runs the installer or the exe. Signing puts a verified publisher on the files.

DockWhale uses **[SignPath Foundation](https://signpath.org)**: free code signing for open-source projects, with a
certificate issued to the Foundation (so the publisher shown is "SignPath Foundation", not your own name).

The release pipeline is ready. When the SignPath secrets below exist in the GitHub repository, the next release
signs `DockWhale.exe`, builds the installer with the signed exe, signs the MSI, checks that both signatures are valid,
and fails the release if they are not. Without the secrets, releases are built unsigned exactly as before.

## What SignPath requires (and where this repo stands)

| Requirement | Status |
| --- | --- |
| Public repository | Done. |
| OSI-approved open-source license | Done: GPL-3.0, in `LICENSE`. It is an OSI-approved copyleft license, so SignPath accepts it. If you plan to sell a paid version, tell SignPath in your application. |
| Code signing policy shown on the project page | Done: "Code signing policy" section in the README (roles and privacy). Update it with SignPath's required sentence once you are accepted. |
| Builds on GitHub-hosted runners from the repository | Done: the Release workflow. |
| A released, working, maintained project | Releases exist (0.0.x). SignPath may ask for more history. |
| No malware, no bundled software that is not open source | The app is self-contained .NET with open-source libraries. |

## Setup

1. **Apply** at <https://signpath.org/apply> (SignPath Foundation, open-source projects). Give the repository URL, the
   license and a short description. Approval is manual and can take some time.
2. After approval, in the SignPath web app create or accept the **project** (suggested slug `DockWhale`), and the
   **signing policy** `release-signing` (SignPath normally requires an approval step; you are the approver).
3. Create two **artifact configurations**:
   - slug `exe`, for a zip that contains `DockWhale.exe`:
     ```xml
     <artifact-configuration xmlns="http://signpath.io/artifact-configuration/v1">
       <zip-file>
         <pe-file path="DockWhale.exe"><authenticode-sign /></pe-file>
       </zip-file>
     </artifact-configuration>
     ```
   - slug `msi`, for a zip that contains the installer:
     ```xml
     <artifact-configuration xmlns="http://signpath.io/artifact-configuration/v1">
       <zip-file>
         <msi-file path="*.msi"><authenticode-sign /></msi-file>
       </zip-file>
     </artifact-configuration>
     ```
4. Connect GitHub as the trusted build system in SignPath (the SignPath GitHub app), and create an **API token** for a
   CI user with permission to submit requests to this project.
5. In GitHub, **Settings, Secrets and variables, Actions**:

| Kind | Name | Value |
| --- | --- | --- |
| Secret | `SIGNPATH_API_TOKEN` | The CI user's API token |
| Secret | `SIGNPATH_ORGANIZATION_ID` | Your SignPath organization id |
| Variable (optional) | `SIGNPATH_PROJECT_SLUG` | Defaults to `DockWhale` |
| Variable (optional) | `SIGNPATH_POLICY_SLUG` | Defaults to `release-signing` |
| Variable (optional) | `SIGNPATH_EXE_CONFIG_SLUG` | Defaults to `exe` |
| Variable (optional) | `SIGNPATH_MSI_CONFIG_SLUG` | Defaults to `msi` |

6. Push to `main` or run the Release workflow. The log shows the signing steps and "Check the signatures", and the
   release notes then say the files are signed.

The signing steps were written from SignPath's documentation and have **not been run yet**, because the project is not
approved. Expect small fixes (slugs, artifact configuration) on the first signed run.

## What to expect afterwards

- The UAC prompt and the file's **Properties, Digital Signatures** tab name the publisher (SignPath Foundation).
- SmartScreen also judges **reputation**. A new signature can still show a notice for a while until enough people have
  installed it. Signing is the required first step, and the notice then names a publisher instead of "unknown".
- Signed files are timestamped by SignPath, so the signature stays valid after the certificate expires.

## Other routes

If SignPath does not accept the project: **Azure Trusted Signing** (about 10 USD a month, identity validation, an action
for GitHub) or a commercial certificate with a cloud-held key (SSL.com, DigiCert, Sectigo). Downloadable `.pfx` files are
no longer issued for new certificates. The workflow would need one different pair of steps.

## Checking a file

```powershell
Get-AuthenticodeSignature .\DockWhale-0.0.4-win-x64.msi | Format-List Status, SignerCertificate
```

`Status` must be `Valid`.
