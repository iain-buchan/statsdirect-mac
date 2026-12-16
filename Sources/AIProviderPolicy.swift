import Foundation
import CoreFoundation

/// Public-client IDs identify a registration. No secret is distributed with the app.
struct CopilotRegistration: Equatable {
    let tenant: String
    let client: String
    var key: String { tenant + "/" + client }
    static let preview = CopilotRegistration(tenant: "4d5f7035-0b78-4fdb-bb2c-8a910b300ffd",
                                             client: "376eaaba-acfd-4e77-96ec-7daed7b236be")
}

/// The MDM keys are independent of the user's default. A lock never writes the
/// user's choice, so removing a profile restores that choice.
struct AIProviderPolicy: Equatable {
    let provider: AIProvider
    let locked: Bool
    let registration: CopilotRegistration?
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
        provider = lock ?? preferred
        if let tenant = guid("CopilotTenantId"), let client = guid("CopilotClientId") {
            registration = .init(tenant: tenant, client: client)
        } else if !locked && managed["CopilotTenantId"] == nil && managed["CopilotClientId"] == nil {
            registration = .preview
        } else {
            registration = nil
        }
        let badRegistration = registration == nil && (lock == .copilot || managed["CopilotTenantId"] != nil || managed["CopilotClientId"] != nil)
        let badDisable = managed["DisableOnlineTutor"] != nil && !(managed["DisableOnlineTutor"] is Bool)
        invalidConfiguration = locked && lock == nil || badRegistration || badDisable
        blocked = disabled || (managed["DisableOnlineTutor"] as? Bool == true) || invalidConfiguration
    }
    func allows(_ candidate: AIProvider) -> Bool { !blocked && candidate == provider }
    var explanation: String {
        if invalidConfiguration { return "Online AI is unavailable. Ask your IT administrator to check the provider, tenant and application settings." }
        if blocked { return AIConnectionText.disabledHelp }
        if locked { return "Your organisation requires \(provider.name)." }
        return ""
    }
}
