import SwiftUI

@main
struct CCKMobileApp: App {
    var body: some Scene {
        WindowGroup { RootView() }
    }
}

enum AppLanguage: String, CaseIterable, Identifiable {
    case sk, en, cs
    var id: String { rawValue }
    var name: String {
        switch self { case .sk: "Slovenčina"; case .en: "English"; case .cs: "Čeština" }
    }
    var locale: Locale {
        Locale(identifier: self == .sk ? "sk_SK" : self == .cs ? "cs_CZ" : "en_GB")
    }
    func t(_ sk: String, _ en: String, _ cs: String) -> String {
        switch self { case .sk: sk; case .en: en; case .cs: cs }
    }
    func title(_ status: DemoStatus) -> String {
        switch status {
        case .valid: t("V termíne", "Valid", "V termínu")
        case .soon: t("Končí kalibrácia", "Due soon", "Končí kalibrace")
        case .overdue: t("Po termíne", "Overdue", "Po termínu")
        case .unknown: t("Bez termínu", "No due date", "Bez termínu")
        case .failed: t("NEPOUŽÍVAŤ", "DO NOT USE", "NEPOUŽÍVAT")
        }
    }
}

private let navy = Color(red: 0.095, green: 0.23, blue: 0.34)

extension DemoStatus {
    var tint: Color {
        switch self {
        case .valid: .green
        case .soon: .orange
        case .overdue, .failed: .red
        case .unknown: .secondary
        }
    }
    var symbol: String {
        switch self {
        case .valid: "checkmark.circle"
        case .soon: "clock"
        case .overdue: "exclamationmark.triangle"
        case .unknown: "questionmark.circle"
        case .failed: "xmark.octagon"
        }
    }
}

struct RootView: View {
    @AppStorage("mobile.language") private var language = "sk"
    @AppStorage("mobile.warningWeeks") private var warningWeeks = 3
    @State private var tab = 0
    @State private var filter: DemoStatus?
    @State private var query = ""
    @State private var items = DemoCatalog.sample()
    private var l: AppLanguage { AppLanguage(rawValue: language) ?? .sk }
    private var days: Int { min(52, max(1, warningWeeks)) * 7 }

    var body: some View {
        TabView(selection: $tab) {
            NavigationStack {
                ScrollView {
                    VStack(alignment: .leading, spacing: 18) {
                        VStack(alignment: .leading, spacing: 5) {
                            Text("VCK Metrology Center").font(.title2.bold())
                            Text("CCK-MC Mobile · 0.1.0 DEV").font(.subheadline)
                        }
                        .foregroundStyle(.white)
                        .padding(20)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(navy, in: RoundedRectangle(cornerRadius: 18))
                        Label(l.t("Iba fiktívne údaje • bez pripojenia", "Sample data only • offline", "Pouze fiktivní data • offline"), systemImage: "testtube.2")
                            .font(.footnote.weight(.medium)).foregroundStyle(.secondary)
                        Text(l.t("Prehľad meradiel", "Instrument overview", "Přehled měřidel")).font(.headline)
                        LazyVGrid(columns: [GridItem(.adaptive(minimum: 145), spacing: 12)], spacing: 12) {
                            metric(l.t("Všetky meradlá", "All instruments", "Všechna měřidla"), items.count, "ruler", navy, nil)
                            ForEach(DemoStatus.allCases, id: \.self) { state in
                                metric(l.title(state), items.filter { $0.status(on: Date(), warningDays: days) == state }.count, state.symbol, state.tint, state)
                            }
                        }
                        Text(l.t("Dôležité upozornenia", "Important alerts", "Důležitá upozornění")).font(.headline)
                        ForEach(items.filter {
                            let s = $0.status(on: Date(), warningDays: days)
                            return s == .overdue || s == .soon || s == .failed
                        }) { item in
                            NavigationLink {
                                InstrumentDetail(item: item, language: l, warningDays: days)
                            } label: { InstrumentRow(item: item, language: l, warningDays: days) }
                            .buttonStyle(.plain)
                        }
                    }.padding()
                }
                .background(Color(uiColor: .systemGroupedBackground))
                .navigationTitle(l.t("Dashboard", "Dashboard", "Přehled"))
                .navigationBarTitleDisplayMode(.inline)
            }
            .tabItem { Label(l.t("Prehľad", "Dashboard", "Přehled"), systemImage: "rectangle.grid.2x2") }.tag(0)

            NavigationStack {
                List {
                    Section {
                        Picker(l.t("Stav", "Status", "Stav"), selection: $filter) {
                            Text(l.t("Všetky", "All", "Všechny")).tag(DemoStatus?.none)
                            ForEach(DemoStatus.allCases, id: \.self) { s in Text(l.title(s)).tag(Optional(s)) }
                        }
                    }
                    Section {
                        let found = DemoCatalog.filtered(items, query: query, status: filter, today: Date(), warningDays: days)
                        if found.isEmpty { Text(l.t("Žiadne výsledky", "No results", "Žádné výsledky")).foregroundStyle(.secondary) }
                        ForEach(found) { item in
                            NavigationLink {
                                InstrumentDetail(item: item, language: l, warningDays: days)
                            } label: { InstrumentRow(item: item, language: l, warningDays: days) }
                        }
                    }
                }
                .navigationTitle(l.t("Meradlá", "Instruments", "Měřidla"))
                .searchable(text: $query, prompt: Text(l.t("ID, názov, oddelenie", "ID, name, department", "ID, název, oddělení")))
            }
            .tabItem { Label(l.t("Meradlá", "Instruments", "Měřidla"), systemImage: "ruler") }.tag(1)

            NavigationStack {
                List {
                    Section(l.t("Jazyk aplikácie", "Application language", "Jazyk aplikace")) {
                        Picker(l.t("Jazyk", "Language", "Jazyk"), selection: $language) {
                            ForEach(AppLanguage.allCases) { lang in Text(lang.name).tag(lang.rawValue) }
                        }
                    }
                    Section(l.t("Upozornenia", "Alerts", "Upozornění")) {
                        Stepper(l.t("Týždne: ", "Weeks: ", "Týdny: ") + String(warningWeeks), value: $warningWeeks, in: 1...52)
                    }
                    Section(l.t("Informácie", "About", "Informace")) {
                        LabeledContent("Version", value: "0.1.0 DEV")
                        Text(l.t("Testovací prototyp. Žiadne firemné údaje, účty, certifikáty ani spojenie s Windows databázou.", "Test prototype. No company data, accounts, certificates or connection to the Windows database.", "Testovací prototyp. Žádná firemní data, účty, certifikáty ani spojení s Windows databází."))
                        Button(l.t("Obnoviť testovacie dáta", "Refresh sample data", "Obnovit testovací data")) {
                            items = DemoCatalog.sample()
                            filter = nil
                            query = ""
                        }
                    }
                }
                .navigationTitle(l.t("Nastavenia", "Settings", "Nastavení"))
            }
            .tabItem { Label(l.t("Nastavenia", "Settings", "Nastavení"), systemImage: "gearshape") }.tag(2)
        }
        .tint(navy)
        .environment(\.locale, l.locale)
    }

    private func metric(_ title: String, _ count: Int, _ symbol: String, _ color: Color, _ state: DemoStatus?) -> some View {
        Button {
            filter = state
            query = ""
            tab = 1
        } label: {
            VStack(alignment: .leading, spacing: 10) {
                Image(systemName: symbol).font(.title3).foregroundStyle(color)
                Text(count.formatted()).font(.system(.largeTitle, design: .rounded).bold()).foregroundStyle(color)
                Text(title).font(.subheadline).foregroundStyle(.primary)
            }
            .padding(14)
            .frame(maxWidth: .infinity, minHeight: 128, alignment: .leading)
            .background(Color(uiColor: .secondarySystemGroupedBackground), in: RoundedRectangle(cornerRadius: 16))
        }
        .buttonStyle(.plain)
        .accessibilityElement(children: .combine)
    }
}

struct InstrumentRow: View {
    let item: DemoInstrument
    let language: AppLanguage
    let warningDays: Int
    var body: some View {
        let status = item.status(on: Date(), warningDays: warningDays)
        HStack(spacing: 12) {
            Image(systemName: status.symbol).font(.title2).foregroundStyle(status.tint).frame(width: 30)
            VStack(alignment: .leading, spacing: 4) {
                Text(item.name).font(.headline).foregroundStyle(.primary)
                Text(item.id + " · " + item.department).font(.caption).foregroundStyle(.secondary)
                Text(language.title(status)).font(.caption.weight(.semibold)).foregroundStyle(status.tint)
            }
            Spacer(minLength: 0)
        }
        .padding(.vertical, 7)
        .accessibilityElement(children: .combine)
    }
}

struct InstrumentDetail: View {
    let item: DemoInstrument
    let language: AppLanguage
    let warningDays: Int
    var body: some View {
        let status = item.status(on: Date(), warningDays: warningDays)
        Form {
            Section {
                Label(language.title(status), systemImage: status.symbol).font(.headline).foregroundStyle(status.tint)
                if status == .failed {
                    Text(language.t("Meradlo je nevyhovujúce. Nepoužívať.", "Instrument failed. Do not use.", "Měřidlo nevyhovuje. Nepoužívat.")).foregroundStyle(.red)
                }
            }
            Section(language.t("Identifikácia", "Identification", "Identifikace")) {
                LabeledContent("Asset ID", value: item.id)
                LabeledContent(language.t("Názov", "Name", "Název"), value: item.name)
                LabeledContent(language.t("Oddelenie", "Department", "Oddělení"), value: item.department)
                LabeledContent(language.t("Sériové číslo", "Serial number", "Sériové číslo"), value: item.serial)
            }
            Section(language.t("Kalibrácia", "Calibration", "Kalibrace")) {
                LabeledContent(language.t("Nasledujúca kalibrácia", "Next calibration", "Následující kalibrace")) {
                    if let due = item.due { Text(due, format: .dateTime.day().month().year()) }
                    else { Text("—") }
                }
            }
            Section {
                Text(language.t("Certifikáty, príjem/výdaj a živá synchronizácia budú dostupné až po pripojení schváleného API.", "Certificates, intake/release and live synchronization require the approved API.", "Certifikáty, příjem/výdej a živá synchronizace vyžadují schválené API.")).font(.footnote).foregroundStyle(.secondary)
            }
        }
        .navigationTitle(item.id)
        .navigationBarTitleDisplayMode(.inline)
    }
}
