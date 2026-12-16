# AI providers on managed Macs

Open **Help → AI Options…**. Choose **Microsoft Copilot (work or school)** and sign in with a Microsoft 365 organisational account. StatsDirect checks the saved connection when the assistant opens. Sign-in alone sends no StatsDirect documents. Copilot uses a separate connection from ChatGPT.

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

Setting **DisableOnlineTutor** to true disables every online assistant. With a provider lock, users cannot change providers. With **AIProvider** omitted, users can choose. Supply both IDs to offer the organisation's Copilot alongside ChatGPT. The value **ChatGPT** locks the existing connection. An invalid policy, a partial registration or a Copilot lock without both IDs blocks online AI. An unavailable service never routes a question to a different provider.

An unmanaged installation without either ID offers a preview limited to the StatsDirect Ltd test tenant. An organisation should deploy its own IDs. The preview is unsuitable for patient information. A local `defaults write` command is not an administrator-enforced profile.

## What travels

The Mac stores a refresh grant for the registration in the signed-in user's Keychain. The user can sign out of StatsDirect independently of their browser. A change of provider or recipient withdraws document permissions. The identity for saved conversation boundaries includes the provider, tenant, client and Microsoft user ID.

Each Copilot question starts a fresh remote conversation. StatsDirect supplies the current question, permitted recent history and approved local context. It disables [web grounding on each request](https://learn.microsoft.com/en-us/microsoft-365/copilot/extensibility/work-iq/rest/copilotconversation-chat). Enterprise grounding and the organisation's Microsoft 365 controls still apply. Copilot cannot invoke StatsDirect tools. Users review suggested R code before running it.

For data questions, select one visible rectangle of at most 32 columns and 4,000 cells. A cursor alone supplies no cells. Workbook headings can accompany the selected values. The unchanged public Example opened through Help shares automatically in its own worksheet conversation. Reading a report from that pane still needs a separate Yes. Report and Script AI use the snapshots the user approves. Learning can include the focused document from Tutor context. Do not include person identifiers.

## Deployment acceptance

Test a managed Mac with synthetic material. Confirm the provider is locked in AI Options, sign in and restart the app, verify the account on Send, and confirm that a failed Microsoft connection offers no fallback. Repeat after disabling online AI. Check the organisation's Conditional Access, licence, data handling and retention requirements before deployment. Offline tests cannot establish those results.

Run `Scripts/test-copilot.sh` against a built local app for the synthetic transport test and the native controls. It uses its own bundle identifier and an in-memory sign-in store. The browser callback is loopback only.
