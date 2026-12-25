import Foundation

/// The choices of Analysis Options and Graphics Options: kept in the app's preferences, and sent to the engine with each run.
/// The engine reads each value by itself, as Windows does. What a request cannot carry, such as a date in a damaged preferences
/// file, is left out here, so that it costs only itself.
enum SavedOptions {
    static let analysis = "analysisDefaults", graphics = "graphicsOptions"

    static func read(_ key: String) -> [String: Any] {
        (UserDefaults.standard.dictionary(forKey: key) ?? [:]).filter { _, value in
            if let number = value as? NSNumber { return number.doubleValue.isFinite }
            return value is String
        }
    }
    /// What the engine takes with a run; empty if no option was ever saved.
    static var forRun: [String: Any] {
        var options = read(analysis)
        let charts = read(graphics)
        if !charts.isEmpty { options["graphics"] = charts }
        return options
    }
}
