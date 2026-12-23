import Foundation
import CoreFoundation

/// Public-client IDs identify a registration. No secret is distributed with the app.
struct CopilotRegistration: Equatable {
    let tenant: String
    let client: String
    var key: String { tenant + "/" + client }
}

/// The MDM keys are independent of the user's default. A lock never writes the
/// user's choice, so removing a profile restores that choice.
struct AIProviderPolicy: Equatable {
    let provider: AIProvider
    let locked: Bool
    /// The organisation's own. StatsDirect supplies none, so without one nobody could sign in and Copilot is not offered.
    let registration: CopilotRegistration?
    /// The saved choice is Copilot and no organisation has set it up here. Another provider is never started in its place.
    let needsChoice: Bool
    let blocked: Bool
    let invalidConfiguration: Bool

    static var current: Self {
        // Read imposed values from the application domain. An ordinary preference
        // or launch argument must never supply a tenant, client or provider lock.
        var managed: [String: Any] = [:]
        for key in ["AIProvider", "CopilotTenantId", "CopilotClientId", "DisableOnlineTutor"] {
            if CFPreferencesAppValueIsForced(key as CFString, kCFPreferencesCurrentApplication) {
                managed[key] = CFPreferencesCopyAppValue(key as CFString, kCFPreferencesCurrentApplication) ?? NSNull()
            }
        }
        return Self(managed: managed, preferred: AIProviderPreference.defaultProvider,
                    disabled: UserDefaults.standard.bool(forKey: "DisableOnlineTutor"))
    }

    init(managed: [String: Any], preferred: AIProvider, disabled: Bool = false) {
        func guid(_ key: String) -> String? {
            guard let s = managed[key] as? String, let id = UUID(uuidString: s),
                  id.uuidString != "00000000-0000-0000-0000-000000000000" else { return nil }
            return id.uuidString.lowercased()
        }
        let forced = managed["AIProvider"]
        let lock = AIProvider.named((forced as? String)?.lowercased())
        locked = forced != nil
        if let tenant = guid("CopilotTenantId"), let client = guid("CopilotClientId") {
            registration = .init(tenant: tenant, client: client)
        } else {
            registration = nil
        }
        let badRegistration = registration == nil && (lock == .copilot || managed["CopilotTenantId"] != nil || managed["CopilotClientId"] != nil)
        let badDisable = managed["DisableOnlineTutor"] != nil && !(managed["DisableOnlineTutor"] is Bool)
        // Turned off comes first, as on Windows: then there is nothing for IT to put right.
        let off = disabled || managed["DisableOnlineTutor"] as? Bool == true
        invalidConfiguration = !off && (locked && lock == nil || badRegistration || badDisable)
        blocked = off || invalidConfiguration
        needsChoice = !locked && !blocked && preferred == .copilot && registration == nil
        provider = lock ?? (needsChoice ? .chatGPT : preferred)
    }
    static let copilotNotSetUp = "Microsoft Copilot is available only where your organisation has set it up."
    func allows(_ candidate: AIProvider) -> Bool { !blocked && !needsChoice && candidate == provider }
    /// Copilot can be chosen only where an organisation has set it up, or where it is the provider in use.
    var offersCopilot: Bool { registration != nil || provider == .copilot }
    /// The providers that can be made the provider in use. Listing Copilot for the request never makes it one of them.
    var choosable: [AIProvider] { AIProvider.available.filter { $0 != .copilot || offersCopilot } }
    /// The providers AI Options lists. Microsoft Copilot is listed where it can be chosen, and also where the user is free to
    /// ask IT for it: there, choosing it shows the request in place of a sign-in and changes no provider (Windows 5.4.15).
    var offered: [AIProvider] { AIProvider.available.filter { $0 != .copilot || offersCopilot || asksForCopilot } }
    /// Nobody has set up Copilot here and the choice of provider is the user's, so AI Options helps them ask their IT team for it.
    var canRequestCopilot: Bool { registration == nil && !locked && !blocked }
    /// Choosing Microsoft Copilot in AI Options shows the request for IT, and leaves the provider in use as it is.
    var asksForCopilot: Bool { canRequestCopilot && !offersCopilot }
    var explanation: String {
        if invalidConfiguration { return "AI settings are incomplete or invalid. Ask IT to check AIProvider, CopilotTenantId and CopilotClientId." }
        if blocked { return AIConnectionText.disabledHelp }
        if locked { return "Your organisation requires \(provider.name)." }
        return ""
    }
}
