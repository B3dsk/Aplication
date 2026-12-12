import Foundation

enum DemoStatus: String, CaseIterable {
    case valid, soon, overdue, unknown, failed, invalid, restricted, retired, inCalibration, unreviewed
}

struct DemoInstrument: Identifiable {
    let id: String
    let name: String
    let department: String
    let serial: String
    let due: Date?
    let failed: Bool
    var state: String? = nil

    func status(on today: Date, warningDays: Int = 21, calendar: Calendar = .current) -> DemoStatus {
        if failed { return .failed }
        switch state {
        case "invalid": return .invalid
        case "restricted": return .restricted
        case "retired": return .retired
        case "in_calibration": return .inCalibration
        case "unreviewed": return .unreviewed
        case "valid", nil: break
        default: return .unreviewed
        }
        guard let due else { return .unknown }
        let days = calendar.dateComponents([.day], from: calendar.startOfDay(for: today), to: calendar.startOfDay(for: due)).day ?? 0
        if days < 0 { return .overdue }
        return days <= warningDays ? .soon : .valid
    }
}

enum DemoCatalog {
    static func sample(today: Date = Date(), calendar: Calendar = .current) -> [DemoInstrument] {
        func due(_ offset: Int) -> Date? { calendar.date(byAdding: .day, value: offset, to: calendar.startOfDay(for: today)) }
        return [
            .init(id: "DEMO-001", name: "Digital caliper", department: "DEMO A", serial: "S-001", due: due(-5), failed: false),
            .init(id: "DEMO-002", name: "Torque wrench", department: "DEMO A", serial: "S-002", due: due(10), failed: false),
            .init(id: "DEMO-003", name: "Multimeter", department: "DEMO B", serial: "S-003", due: due(90), failed: false),
            .init(id: "DEMO-004", name: "Dial indicator", department: "DEMO B", serial: "S-004", due: nil, failed: false),
            .init(id: "DEMO-005", name: "Pressure gauge", department: "DEMO A", serial: "S-005", due: due(60), failed: true),
            .init(id: "DEMO-006", name: "Micrometer", department: "DEMO C", serial: "S-006", due: due(120), failed: false)
        ]
    }
    static func filtered(_ items: [DemoInstrument], query: String, status: DemoStatus?, today: Date, warningDays: Int) -> [DemoInstrument] {
        let term = query.trimmingCharacters(in: .whitespacesAndNewlines)
        return items.filter { item in
            (status == nil || item.status(on: today, warningDays: warningDays) == status) &&
            (term.isEmpty || [item.id, item.name, item.department, item.serial].contains { $0.localizedCaseInsensitiveContains(term) })
        }
    }
}
