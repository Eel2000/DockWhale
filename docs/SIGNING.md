# Code signing

Releases are built unsigned today, so Windows SmartScreen says "Windows protected your PC" and shows an unknown
publisher the first time someone runs the installer or the exe. Signing puts **Eliezer Bwana** (or your company)
on the files as a verified publisher.

The release pipeline is already prepared: when the signing secrets below exist in the GitHub repository,
the next release signs `DockWhale.exe` and the MSI, checks that both signatures are valid, and fails the release
if they are not. Without the secrets, releases are built unsigned exactly as before.

**What only you can do:** a signing certificate is issued to a verified person or company, so you have to apply for it.
The pipeline cannot do that for you.

## Choosing a route

Since June 2023, new code-signing certificates must keep their private key in a hardware security module or a cloud
service, so you cannot download a `.pfx` file and put it in GitHub any more. Use a cloud signing service:

| Route | Cost | Fits this project? |
| --- | --- | --- |
| **Azure Trusted Signing** (Microsoft) | About 10 USD a month | **Prepared in the pipeline.** Identity checks apply; availability depends on your country and on whether you sign up as a person or an organization. |
| **SignPath Foundation** | Free for open-source projects | Needs the repository to be public **with an open-source license** (this repo has none yet) and an application to SignPath. Needs a different step in the workflow. |
| **A commercial certificate with a cloud key** (SSL.com eSigner, DigiCert KeyLocker, Sectigo) | Roughly 100 to 500 USD a year | Works, but needs its own workflow step from the vendor. |

If you tell me which route you pick, I will adapt the workflow.

## Azure Trusted Signing: setup

1. In the Azure portal, create a **Trusted Signing account** and complete the **identity validation**
   (a person or an organization; Microsoft checks documents, which can take days).
2. Create a **certificate profile** of type *Public Trust* in that account.
3. Create an **app registration** (a service principal) with a client secret, and give it the role
   **Trusted Signing Certificate Profile Signer** on the account.
4. In GitHub: **Settings, Secrets and variables, Actions, New repository secret**. Add these six:

| Secret | Value |
| --- | --- |
| `AZURE_TENANT_ID` | Directory (tenant) ID of the app registration |
| `AZURE_CLIENT_ID` | Application (client) ID |
| `AZURE_CLIENT_SECRET` | The client secret value |
| `SIGNING_ENDPOINT` | The account's endpoint, for example `https://eus.codesigning.azure.net/` (use the region of your account) |
| `SIGNING_ACCOUNT` | The Trusted Signing account name |
| `SIGNING_PROFILE` | The certificate profile name |

5. Push to `main` (or run the Release workflow). The log shows the "Sign the app", "Sign the installer" and
   "Check the signatures" steps, and the release notes then say the files are signed.

The signing steps were written from the action's documentation and have **not been run yet**, because no account is
connected. Expect to fix small details (input names, endpoint) on the first signed run.

## What to expect afterwards

- The publisher name appears on the UAC prompt and in the file's **Properties, Digital Signatures** tab.
- SmartScreen judges the publisher's **reputation**. A fresh signature can still show the notice for a while until enough
  people have installed it; signing does not switch the warning off on day one, but it is the required first step and the
  notice then names a publisher instead of "unknown".
- Signed files are timestamped, so the signature stays valid after the certificate expires.

## Checking a file

```powershell
Get-AuthenticodeSignature .\DockWhale-0.0.4-win-x64.msi | Format-List Status, SignerCertificate
```

`Status` must be `Valid`.
