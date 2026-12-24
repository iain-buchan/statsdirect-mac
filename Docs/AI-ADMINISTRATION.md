# AI providers on managed Macs

Open **Help → AI Options…** or **StatsDirect → Settings…**. ChatGPT is the initial selection on an unmanaged Mac. Changing provider keeps each service’s credentials separate and withdraws sharing permissions. Confirm sharing again for the new recipient.

## Microsoft Copilot

Microsoft Copilot is available only where an organisation has set it up. StatsDirect supplies no Microsoft registration of its own, so nobody can sign in to Copilot until an organisation deploys its two IDs (below).

Until then, AI Options lists Copilot for people who may choose their own provider. Choosing it shows how to ask for it, and the provider in use stays as it is. **Email IT…** opens an email for them to address, check and send. **Copy request** copies the same words for a support ticket. **IT setup guide** opens the instructions in StatsDirect Help, without an internet connection. The request is fixed text, with nothing about the person, their work or their computer, and none of the three contacts an AI provider. It is not shown once Copilot is set up, where another provider is required or where online AI is turned off. If the settings are incomplete or invalid, online AI stays blocked and only the guide is offered.

With the IDs in place, choose **Microsoft Copilot (work or school)** and sign in with a Microsoft 365 organisational account. StatsDirect checks the saved connection when the assistant opens. Sign-in alone sends no StatsDirect documents. Copilot uses a separate connection from ChatGPT.

## Deployment for an NHS trust or another organisation

1. In the organisation's Microsoft Entra tenant, register a single-tenant public desktop client with the mobile/desktop redirect URI `http://localhost`. StatsDirect uses the system browser, an ephemeral loopback port and the authorisation code flow with PKCE. There is no client secret.
2. Check Microsoft 365 entitlement and the organisation's Work IQ settings. Review and grant administrator consent for the delegated scope `api://workiq.svc.cloud.microsoft/WorkIQAgent.Ask`. The client also requests `openid profile offline_access`. [Microsoft's permission description](https://learn.microsoft.com/en-us/microsoft-365/copilot/extensibility/work-iq/permissions) includes access to Microsoft 365 resources available to the user, including write access. Review the scope against local requirements before enabling it.
3. Deploy the following **forced** application preferences with the device management service. The domain for this build is `com.statsdirect.viewer.prototype`. Replace the example IDs with the actual Directory (tenant) ID and Application (client) ID. Do not enter a secret or an application object ID.

| Managed key | Type | Value for Copilot only |
|---|---|---|
| AIProvider | String | MicrosoftCopilot |
| CopilotTenantId | String | The organisation's tenant GUID |
| CopilotClientId | String | The public application GUID |
| DisableOnlineTutor | Boolean | false or absent |

Setting **DisableOnlineTutor** to true disables every online assistant. With a provider lock, users cannot change providers. With **AIProvider** omitted, users can choose. Supply both IDs to offer the organisation's Copilot alongside ChatGPT. Use **ChatGPT** or **Claude** instead of **MicrosoftCopilot** to lock the app to one of those services. Omit the two Copilot IDs if Copilot is unavailable. An invalid policy, a partial registration or a Copilot lock without both IDs blocks online AI. An unavailable service never routes a question to a different provider.

If an organisation withdraws its IDs, StatsDirect asks anyone who had chosen Copilot to choose another provider, and contacts no service until they do. A local `defaults write` command is not an administrator-enforced profile.

## Claude

1. Choose **Claude (API key) → Set up Claude…**. Use **Open Claude Console** to open [API keys](https://platform.claude.com/keys/api-keys). Check your approved workspace and [API credits](https://support.claude.com/en/articles/17154008-monthly-api-credits-for-max-ultra-and-team-plans) before sending a question.
2. Choose **Keys → Create key**. If the Console asks where the key will be used, choose **Somewhere else** or **Continue with an API key**. The local-machine option is for command-line sign-in. Create a developer key for one workspace. Never enter an admin key or copy a key into chat, a workbook or a managed profile.
3. Copy the key, return to StatsDirect and choose **Paste key and connect**. StatsDirect reads the clipboard only then, and uses nothing from it except a Claude key. macOS may ask whether StatsDirect can paste. You can also paste the key into the masked box and choose **Connect**. StatsDirect reads the [available models](https://platform.claude.com/docs/en/api/models/list) without sending a question or documents. After verification, the Mac Keychain holds the key and its model choice. For a new key the app starts with the newest Sonnet model, then Haiku, then Opus. If the saved model is withdrawn, the app uses the first model in the list, which can cost a different amount, and AI Options says so until you choose one.
4. **Change API key…** keeps a working key in place if the new one fails verification. **Remove key** clears the local copy. Revoke the key in Claude Console if it must stop working elsewhere.

Claude receives a fresh [Messages request](https://platform.claude.com/docs/en/api/messages/create) with approved context for each turn. The app offers no external tools or web search. A response may use up to 16,000 tokens, including the model’s thinking, and take up to 10 minutes. An answer appears as Claude writes it. Suggested R code stays folded, and its buttons wait until the answer is complete. **Stop** ends the answer at once. An answer that was stopped, cut off by the network or ended at Claude’s output limit is kept as incomplete, and its R code cannot be run from the conversation. StatsDirect shows only Claude’s answer text, never its reasoning. The Send tooltip identifies the saved key as the connection method without showing a key fragment or inferring an email address.

## Google Gemini

Google Gemini works through the Antigravity CLI, a program from Google that runs on the user's Mac. When it is not installed for the user's account, **Continue with Google** opens a set-up window, downloads the program from Google (about 110 MB) and installs it as `~/.local/bin/agy`, where Google's own installer puts it. Sign-in in the browser follows.

- StatsDirect reads Google's release list at `antigravity-cli-auto-updater-974169037036.us-central1.run.app` and downloads the one file that the list names, from `storage.googleapis.com` on 22 December 2026. Only Google's addresses over HTTPS are accepted, also when a download is sent on to another address.
- The download must match the SHA-512 in Google's list, and the program is installed only if it carries Google's Developer ID signature. Nothing of a failed or cancelled download is kept.
- Nothing is downloaded before the user chooses Continue with Google: choosing Google Gemini in AI Options downloads nothing. A program that is already there is never replaced.
- Where the download is blocked, **Get Antigravity CLI…** in AI Options opens Google's Get started page for installing it by hand (choose Antigravity CLI there, not the Antigravity app).
- **DisableOnlineTutor** turns Google Gemini off with every other online assistant, and then nothing is downloaded.

## What travels

The Mac stores a refresh grant for the registration in the signed-in user's Keychain. The user can sign out of StatsDirect independently of their browser. A change of provider or recipient withdraws document permissions. The identity for saved conversation boundaries includes the provider, tenant, client and Microsoft user ID.

Each Copilot question starts a fresh remote conversation. StatsDirect supplies the current question, permitted recent history and approved local context. It disables [web grounding on each request](https://learn.microsoft.com/en-us/microsoft-365/copilot/extensibility/work-iq/rest/copilotconversation-chat). Enterprise grounding and the organisation's Microsoft 365 controls still apply. Copilot cannot invoke StatsDirect tools. An answer appears as Copilot writes it. Suggested R code stays folded, and its buttons wait until the answer is complete. **Stop** ends the answer at once. An answer that was stopped or cut off by the network is kept as incomplete, and its R code cannot be run from the conversation. Users review suggested R code before running it.

For questions to Copilot, Claude or Gemini with a shared workbook, Send includes the selected block of cells: one visible area of more than one cell, at most 32 columns and 4,000 cells. Whole columns chosen by their headings run to the last used row, and whole rows are their used columns. A block that includes hidden or filtered cells, or a hidden heading row, is refused. With no block selected (one cell, or several separate areas) the whole worksheet in view is sent within the same limits. A worksheet that is too large, has hidden rows or columns, or holds cells with errors sends no cells, and AI Assist says why when the reply ends. Workbook headings can accompany the selected values. The unchanged public Example opened through Help shares automatically in its own worksheet conversation. Reading a report from that pane still needs a separate Yes. Report and Script AI use the snapshots the user approves. Learning can include the focused document from Tutor context. Do not include person identifiers. Turning off sharing makes earlier quotations from that scope local to the Mac. Turning it on again requires renewed report permission in Worksheet AI. The local conversation remains available. Open in R can still open an earlier reply for review. It includes dependencies from the same stretch of conversation with that recipient. Running code in an existing R session leaves the user’s environment intact.

## Deployment acceptance

Test a managed Mac with synthetic material. Confirm the provider is locked in AI Options, sign in and restart the app, verify the account on Send, and confirm that a failed Microsoft connection offers no fallback. Repeat after disabling online AI. Check the organisation's Conditional Access, licence, data handling and retention requirements before deployment. Offline tests cannot establish those results.

Run `bash Scripts/test-copilot.sh /path/to/StatsDirect.app` to exercise both new providers in a disposable test host. The test uses synthetic accounts, stubbed provider responses and a local browser callback. Its last part, which `--streaming-only` runs alone, gives both services’ answers as paced synthetic streams, from the cases in `Tests/Fixtures/Streams/streams.json`; Windows keeps that file and runs the same cases. These tests send no live requests, so they cannot show how Claude or Copilot really writes a reply: before a release that changes either connection, ask live questions with `Scripts/test-live-ai.sh`, open the suggested R code and run it. Set `STATSDIRECT_TEST_PROVIDER_KEYCHAIN=1` for the optional two-process Keychain check. It creates and removes two synthetic entries scoped to a random test application identifier.
