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
        case .invalid: t("Neplatné", "Invalid", "Neplatné")
        case .restricted: t("Obmedzené použitie", "Restricted", "Omezené použití")
        case .retired: t("Vyradené", "Retired", "Vyřazené")
        case .inCalibration: t("V kalibrácii", "In calibration", "V kalibraci")
        case .unreviewed: t("Neoverené", "Unverified", "Neověřené")
        }
    }
}

enum MobileTheme: String, CaseIterable, Identifiable {
    case system, light, dark, ocean, forest, violet, amber
    var id: String { rawValue }
    func name(_ l: AppLanguage) -> String {
        switch self {
        case .system: l.t("Podľa systému","System","Podle systému")
        case .light: l.t("VCK svetlá","VCK Light","VCK světlá")
        case .dark: l.t("VCK tmavá","VCK Dark","VCK tmavá")
        case .ocean: l.t("Oceán","Ocean","Oceán")
        case .forest: l.t("Lesná","Forest","Lesní")
        case .violet: l.t("Fialová","Violet","Fialová")
        case .amber: l.t("Jantárová","Amber","Jantarová")
        }
    }
    var scheme: ColorScheme? {
        switch self {
        case .light: .light
        case .dark: .dark
        default: nil
        }
    }
    private var colors: (UIColor,UIColor) {
        switch self {
        case .ocean: (UIColor(red:0.06,green:0.36,blue:0.40,alpha:1),UIColor(red:0.35,green:0.80,blue:0.85,alpha:1))
        case .forest: (UIColor(red:0.15,green:0.34,blue:0.21,alpha:1),UIColor(red:0.53,green:0.85,blue:0.61,alpha:1))
        case .violet: (UIColor(red:0.36,green:0.21,blue:0.55,alpha:1),UIColor(red:0.80,green:0.65,blue:0.97,alpha:1))
        case .amber: (UIColor(red:0.47,green:0.29,blue:0.08,alpha:1),UIColor(red:0.97,green:0.75,blue:0.38,alpha:1))
        default: (UIColor(red:0.095,green:0.23,blue:0.34,alpha:1),UIColor(red:0.48,green:0.75,blue:0.97,alpha:1))
        }
    }
    var header: Color { Color(uiColor: colors.0) }
    var tint: Color {
        let pair = colors
        return Color(uiColor: UIColor { traits in
            traits.userInterfaceStyle == .dark ? pair.1 : pair.0
        })
    }
}


extension DemoStatus {
    var tint: Color {
        switch self {
        case .valid: .green
        case .soon: .orange
        case .overdue, .failed, .invalid: .red
        case .restricted, .inCalibration: .orange
        case .retired, .unreviewed: .secondary
        case .unknown: .secondary
        }
    }
    var symbol: String {
        switch self {
        case .valid: "checkmark.circle"
        case .soon: "clock"
        case .overdue: "exclamationmark.triangle"
        case .unknown: "questionmark.circle"
        case .failed, .invalid: "xmark.octagon"
        case .restricted, .inCalibration: "exclamationmark.circle"
        case .retired, .unreviewed: "questionmark.circle"
        }
    }
}

struct RootView: View {
    @AppStorage("mobile.language") private var language = "sk"
    @AppStorage("mobile.theme") private var themeID = MobileTheme.system.rawValue
    private var theme: MobileTheme { MobileTheme(rawValue: themeID) ?? .system }
    @AppStorage("mobile.warningWeeks") private var warningWeeks = 3
    @State private var tab = 0
    @State private var filter: DemoStatus?
    @State private var query = ""
    @StateObject private var source = MobileSource()
    @AppStorage("mobile.serverAddress") private var serverAddress = ""
    @State private var accessCode = ""
    private var serverHost: Binding<String> {
        Binding(get: { DevClient.hostAndPort(serverAddress) },
                set: { serverAddress = DevClient.hostAndPort($0) })
    }
    private var items: [DemoInstrument] { source.items }
    private var l: AppLanguage { AppLanguage(rawValue: language) ?? .sk }
    private var days: Int { min(52, max(1, warningWeeks)) * 7 }

    var body: some View {
        TabView(selection: $tab) {
            NavigationStack {
                ScrollView {
                    VStack(alignment: .leading, spacing: 18) {
                        VStack(alignment: .leading, spacing: 5) {
                            Text("VCK-METROLOGY CENTER (Mobile Edition)").font(.title2.bold())
                            Text("VCK-METROLOGY CENTER Mobile · 0.2.6 DEV").font(.subheadline)
                        }
                        .foregroundStyle(.white)
                        .padding(20)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(theme.header, in: RoundedRectangle(cornerRadius: 18))
                        Label(source.serverMode ? (source.online ? "ONLINE · LOCAL DEV" : "OFFLINE · LOCAL DEV") : l.t("Iba fiktívne údaje • bez pripojenia", "Sample data only • offline", "Pouze fiktivní data • offline"), systemImage: source.online ? "wifi" : "wifi.slash")
                            .font(.footnote.weight(.medium)).foregroundStyle(source.online ? Color.green : Color.secondary)
                        if let last = source.lastSync { Text(l.t("Posledná synchronizácia: ", "Last sync: ", "Poslední synchronizace: ") + last.formatted()).font(.caption) }
                        if source.serverMode && !source.online { Text(l.t("Údaje nie sú dostupné. Skontroluj pripojenie.", "Data unavailable. Check connection.", "Data nejsou dostupná. Zkontroluj připojení.")).foregroundStyle(.orange).font(.footnote) }
                        Text(l.t("Prehľad meradiel", "Instrument overview", "Přehled měřidel")).font(.headline)
                        LazyVGrid(columns: [GridItem(.adaptive(minimum: 145), spacing: 12)], spacing: 12) {
                            metric(l.t("Všetky meradlá", "All instruments", "Všechna měřidla"), items.count, "ruler", theme.tint, nil)
                            ForEach(DemoStatus.allCases, id: \.self) { state in
                                metric(l.title(state), items.filter { $0.status(on: Date(), warningDays: days) == state }.count, state.symbol, state.tint, state)
                            }
                        }
                        Text(l.t("Dôležité upozornenia", "Important alerts", "Důležitá upozornění")).font(.headline)
                        ForEach(items.filter {
                            let s = $0.status(on: Date(), warningDays: days)
                            return [.overdue, .soon, .failed, .invalid, .restricted, .unreviewed].contains(s)
                        }) { item in
                            NavigationLink {
                                InstrumentDetail(item: item, language: l, warningDays: days, source: source)
                            } label: { InstrumentRow(item: item, language: l, warningDays: days) }
                            .buttonStyle(.plain)
                        }
                    }.padding()
                }
                .background(Color(uiColor: .systemGroupedBackground))
                .refreshable { await source.refresh() }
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
                                InstrumentDetail(item: item, language: l, warningDays: days, source: source)
                            } label: { InstrumentRow(item: item, language: l, warningDays: days) }
                        }
                    }
                }
                .refreshable { await source.refresh() }
                .navigationTitle(l.t("Meradlá", "Instruments", "Měřidla"))
                .searchable(text: $query, prompt: Text(l.t("ID, názov, oddelenie", "ID, name, department", "ID, název, oddělení")))
            }
            .tabItem { Label(l.t("Meradlá", "Instruments", "Měřidla"), systemImage: "ruler") }.tag(1)

            NavigationStack {
                List {
                    if source.online, let client = source.client {
                        CertificateList(asset: nil, language: l, client: client)
                    } else {
                        Text(l.t("Pripoj sa k DEV serveru.", "Connect to the DEV server.", "Připoj se k DEV serveru."))
                    }
                }
                .navigationTitle(l.t("Certifikáty a PDF", "Certificates and PDFs", "Certifikáty a PDF"))
            }
            .tabItem { Label(l.t("Certifikáty", "Certificates", "Certifikáty"), systemImage: "doc.text") }.tag(3)

            NavigationStack {
                List {
                    Section(l.t("Zdroj údajov – lokálny DEV server", "Data source – local DEV server", "Zdroj dat – místní DEV server")) {
                        HStack(spacing: 0) {
                            Text("http://").foregroundStyle(.secondary)
                            TextField("192.168.1.158:8765", text: serverHost)
                                .keyboardType(.URL)
                                .textInputAutocapitalization(.never)
                                .autocorrectionDisabled()
                                .accessibilityLabel(l.t("IP adresa a port servera", "Server IP address and port", "IP adresa a port serveru"))
                        }.disabled(source.busy)
                        Text(l.t("Zadaj iba IP adresu a port, napr. 192.168.1.158:8765.", "Enter only the IP address and port, e.g. 192.168.1.158:8765.", "Zadej pouze IP adresu a port, např. 192.168.1.158:8765.")).font(.caption).foregroundStyle(.secondary)
                        SecureField(l.t("4-miestny DEV PIN", "4-digit DEV PIN", "4místný DEV PIN"), text: $accessCode).keyboardType(.numberPad).textInputAutocapitalization(.never).autocorrectionDisabled().onChange(of: accessCode) { _, value in accessCode = String(value.filter { $0.isASCII && $0.isNumber }.prefix(4)) }.disabled(source.busy)
                        Button(l.t("Pripojiť / test spojenia", "Connect / test connection", "Připojit / test spojení")) {
                            let address = "http://" + DevClient.hostAndPort(serverAddress), code = accessCode
                            accessCode = ""
                            Task { await source.connect(address: address, token: code) }
                        }.disabled(source.busy || accessCode.count != 4)
                        Button(l.t("Synchronizovať", "Synchronize", "Synchronizovat")) { Task { await source.refresh() } }.disabled(source.busy || !source.serverMode || source.client == nil)
                        if source.busy { ProgressView() }
                        LabeledContent(l.t("Stav spojenia", "Connection status", "Stav spojení"), value: source.online ? "ONLINE" : "OFFLINE")
                        if let last = source.lastSync { LabeledContent(l.t("Posledná synchronizácia", "Last sync", "Poslední synchronizace"), value: last.formatted()) }
                        if !source.error.isEmpty { Text(source.error).foregroundStyle(.red).font(.footnote) }
                        Button(l.t("Odpojiť / fiktívne údaje", "Disconnect / sample data", "Odpojit / fiktivní data")) { source.demo(); accessCode = ""; filter = nil; query = "" }.disabled(source.busy)
                        Text(l.t("Iba anonymizované testovacie dáta, domáca sieť, HTTP bez šifrovania. Kód platí do vypnutia servera.", "Anonymized test data only, trusted home LAN, unencrypted HTTP. Code valid until server stops.", "Pouze anonymizovaná testovací data, domácí síť, nešifrované HTTP. Kód platí do vypnutí serveru.")).font(.footnote).foregroundStyle(.secondary)
                    }
                    UpdateSection(l: l)
                    Section(l.t("Vzhľad aplikácie", "Appearance", "Vzhled aplikace")) {
                        Picker(l.t("Farebná téma", "Color theme", "Barevný motiv"), selection: $themeID) {
                            ForEach(MobileTheme.allCases) { option in
                                HStack { Circle().fill(option.header).frame(width: 14,height: 14); Text(option.name(l)) }
                                    .tag(option.rawValue)
                            }
                        }
                        Text(l.t("Téma sa mení okamžite a ukladá v tomto iPhone.", "Theme changes immediately and is saved on this iPhone.", "Motiv se mění okamžitě a ukládá v tomto iPhonu.")).font(.footnote).foregroundStyle(.secondary)
                    }
                    Section(l.t("Jazyk aplikácie", "Application language", "Jazyk aplikace")) {
                        Picker(l.t("Jazyk", "Language", "Jazyk"), selection: $language) {
                            ForEach(AppLanguage.allCases) { lang in Text(lang.name).tag(lang.rawValue) }
                        }
                    }
                    Section(l.t("Upozornenia", "Alerts", "Upozornění")) {
                        Stepper(l.t("Týždne: ", "Weeks: ", "Týdny: ") + String(warningWeeks), value: $warningWeeks, in: 1...52)
                    }
                    Section(l.t("Informácie", "About", "Informace")) {
                        LabeledContent("Version", value: "0.2.6 DEV")
                        Text(l.t("DEV prototyp, pripojenie iba na čítanie. Produkčné účty a zápis zatiaľ nie sú povolené.", "DEV prototype, read-only connection. Production accounts and writes are not enabled.", "DEV prototyp, pouze čtení. Produkční účty a zápis nejsou povoleny."))
                        Button(l.t("Obnoviť testovacie dáta", "Refresh sample data", "Obnovit testovací data")) {
                            source.demo()
                            filter = nil
                            query = ""
                        }
                    }
                }
                .navigationTitle(l.t("Nastavenia", "Settings", "Nastavení"))
            }
            .tabItem { Label(l.t("Nastavenia", "Settings", "Nastavení"), systemImage: "gearshape") }.tag(2)
        }
        .task {
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(30))
                if Task.isCancelled { break }
                await source.refresh()
            }
        }
        .tint(theme.tint)
        .preferredColorScheme(theme.scheme)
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
    @ObservedObject var source: MobileSource
    var body: some View {
        let status = item.status(on: Date(), warningDays: warningDays)
        ScrollView {
            VStack(alignment: .leading, spacing: 20) {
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
            if source.online, let client = source.client {
                MetadataSections(asset: item.id, language: language, client: client)
            }
            Section(language.t("Certifikáty a PDF", "Certificates and PDFs", "Certifikáty a PDF")) {
                if source.online, let client = source.client {
                    CertificateList(asset: item.id, language: language, client: client)
                } else {
                    Text(language.t("Certifikáty vyžadujú pripojenie k DEV serveru.", "Certificates require a DEV server connection.", "Certifikáty vyžadují připojení k DEV serveru.")).font(.footnote).foregroundStyle(.secondary)
                }
            }
            }
            .padding(16)
            .frame(maxWidth: .infinity, alignment: .leading)
        }
        .navigationTitle(item.id)
        .navigationBarTitleDisplayMode(.inline)
    }
}
