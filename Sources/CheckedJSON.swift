import Foundation

extension JSONSerialization {
    /// `data(withJSONObject:)` ends the app, instead of throwing, on a value JSON cannot hold, such as a word a form read as a number.
    /// Values that come from a page are written with this, which throws. A single value is allowed with `.fragmentsAllowed`.
    static func checkedData(withJSONObject object: Any, options: WritingOptions = []) throws -> Data {
        guard isValidJSONObject([object]), options.contains(.fragmentsAllowed) || isValidJSONObject(object) else {
            throw NSError(domain: "StatsDirect.Analysis", code: 3, userInfo: [NSLocalizedDescriptionKey: "StatsDirect could not read one of the values entered. Check them and try again."])
        }
        return try data(withJSONObject: object, options: options)
    }
}
