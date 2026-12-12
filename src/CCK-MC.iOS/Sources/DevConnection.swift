import SwiftUI
import Foundation
import PDFKit

struct ServerInstrument: Decodable {
    let id: String
    let name: String
    let department: String
    let serial: String
    let due: String?
    let state: String
    func model() -> DemoInstrument {
        let f = DateFormatter()
        f.calendar = Calendar(identifier: .gregorian)
        f.locale = Locale(identifier: "en_US_POSIX")
        f.dateFormat = "yyyy-MM-dd"
        f.isLenient = false
        return DemoInstrument(id: id, name: name, department: department, serial: serial, due: due.flatMap { f.date(from: $0) }, failed: state == "failed", state: state)
    }
}
struct ServerCertificate: Decodable, Identifiable {
    let id: Int64
    let filename: String
    let uploadedAt: String
    let size: Int64
}
struct Health: Decodable {
    let service: String
    let version: Int
    let readOnly: Bool
}
enum DevError: LocalizedError {
    case address, code, http(Int), invalidResponse
    var errorDescription: String? {
        switch self {
        case .address: "Enter a private IPv4 address and port, e.g. 192.168.1.158:8765."
        case .code: "Enter the four-digit DEV PIN shown on the PC."
        case .http(429): "Too many incorrect PIN attempts. Restart the DEV server."
        case .http(let code): "Server HTTP \(code)"
        case .invalidResponse: "Invalid CCK-MC DEV server response."
        }
    }
}
final class NoRedirect: NSObject, URLSessionTaskDelegate, @unchecked Sendable {
    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse, newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) { completionHandler(nil) }
}
struct DevClient {
    let base: URL
    let token: String
    static func hostAndPort(_ address: String) -> String {
        let clean = address.trimmingCharacters(in: .whitespacesAndNewlines)
        if clean.lowercased().hasPrefix("http://") { return String(clean.dropFirst(7)) }
        return clean
    }
    static func validate(_ address: String) throws -> URL {
        guard let c = URLComponents(string: "http://" + hostAndPort(address)),
              c.scheme == "http", let host = c.host, c.port == 8765,
              c.user == nil, c.password == nil, c.query == nil, c.fragment == nil,
              c.path.isEmpty || c.path == "/" else { throw DevError.address }
        let parts = host.split(separator: ".", omittingEmptySubsequences: false)
        let b = parts.compactMap { UInt8($0) }
        guard parts.count == 4, b.count == 4, parts.map(String.init) == b.map({ String($0) }),
              b[0] == 10 || (b[0] == 192 && b[1] == 168) || (b[0] == 172 && (16...31).contains(b[1])) else { throw DevError.address }
        guard let url = URL(string: "http://\(host):8765") else { throw DevError.address }
        return url
    }
    private init(base: URL, token: String) { self.base = base; self.token = token }
    static func pair(address: String, code: String) async throws -> DevClient {
        let base = try validate(address)
        let pin = code.trimmingCharacters(in: .whitespacesAndNewlines)
        guard pin.utf8.count == 4, pin.utf8.allSatisfy({ (48...57).contains($0) }) else { throw DevError.code }
        let provisional = DevClient(base: base, token: pin)
        struct PairResponse: Decodable { let token: String }
        let paired = try JSONDecoder().decode(PairResponse.self, from: await provisional.get("/v1/pair", method: "POST"))
        return try DevClient(address: address, token: paired.token)
    }
    private init(address: String, token: String) throws {
        base = try Self.validate(address)
        let clean = token.trimmingCharacters(in: .whitespacesAndNewlines).uppercased()
        guard clean.count == 32, clean.utf8.allSatisfy({ (48...57).contains($0) || (65...70).contains($0) }) else { throw DevError.code }
        self.token = clean
    }
    func get(_ path: String, query: [URLQueryItem] = [], method: String = "GET") async throws -> Data {
        guard var c = URLComponents(url: base, resolvingAgainstBaseURL: false) else { throw DevError.address }
        c.path = path
        c.queryItems = query.isEmpty ? nil : query
        guard let url = c.url else { throw DevError.address }
        let config = URLSessionConfiguration.ephemeral
        config.timeoutIntervalForRequest = 15
        config.timeoutIntervalForResource = 35
        config.urlCache = nil
        config.httpCookieStorage = nil
        let session = URLSession(configuration: config, delegate: NoRedirect(), delegateQueue: nil)
        defer { session.finishTasksAndInvalidate() }
        var request = URLRequest(url: url)
        request.httpMethod = method
        request.setValue("Bearer " + token, forHTTPHeaderField: "Authorization")
        let (data, response) = try await session.data(for: request)
        guard let r = response as? HTTPURLResponse else { throw DevError.invalidResponse }
        guard r.statusCode == 200 else { throw DevError.http(r.statusCode) }
        guard data.count <= 25 * 1024 * 1024 else { throw DevError.invalidResponse }
        return data
    }
    func health() async throws {
        let h = try JSONDecoder().decode(Health.self, from: await get("/v1/health"))
        guard h.service == "cckmc-local-dev", h.version == 1, h.readOnly else { throw DevError.invalidResponse }
    }
    func instruments() async throws -> [DemoInstrument] {
        try JSONDecoder().decode([ServerInstrument].self, from: await get("/v1/instruments")).map { $0.model() }
    }
    func certificates(asset: String) async throws -> [ServerCertificate] {
        try JSONDecoder().decode([ServerCertificate].self, from: await get("/v1/certificates", query: [.init(name: "asset", value: asset)]))
    }
    func pdf(id: Int64) async throws -> Data {
        let data = try await get("/v1/certificates/\(id)")
        guard data.starts(with: Data("%PDF-".utf8)), data.count <= 20 * 1024 * 1024 else { throw DevError.invalidResponse }
        return data
    }
}

@MainActor final class MobileSource: ObservableObject {
    @Published var items = DemoCatalog.sample()
    @Published var online = false
    @Published var serverMode = false
    @Published var busy = false
    @Published var error = ""
    @Published var lastSync: Date?
    private(set) var client: DevClient?
    private var generation = UUID()
    func connect(address: String, token: String) async {
        guard !busy else { return }
        serverMode = true
        online = false
        items = []
        lastSync = nil
        error = ""
        client = nil
        do {
            busy = true
            client = try await DevClient.pair(address: address, code: token)
            busy = false
            await refresh()
        } catch { busy = false; self.error = error.localizedDescription }
    }
    func refresh() async {
        guard serverMode, !busy, let current = client else { return }
        let revision = generation
        busy = true
        defer { busy = false }
        do {
            try await current.health()
            let next = try await current.instruments()
            guard revision == generation else { return }
            items = next
            online = true
            lastSync = Date()
            error = ""
        } catch {
            guard revision == generation else { return }
            online = false
            items = []
            self.error = error.localizedDescription
            if case DevError.http(401) = error { client = nil }
        }
    }
    func demo() {
        generation = UUID()
        client = nil
        serverMode = false
        online = false
        items = DemoCatalog.sample()
        lastSync = nil
        error = ""
    }
}

struct PDFPreview: UIViewRepresentable {
    let data: Data
    func makeUIView(context: Context) -> PDFView { let v = PDFView(); v.autoScales = true; return v }
    func updateUIView(_ view: PDFView, context: Context) { view.document = PDFDocument(data: data) }
}

struct CertificateList: View {
    let asset: String
    let language: AppLanguage
    let client: DevClient
    @State private var records: [ServerCertificate] = []
    @State private var loading = true
    @State private var downloading = false
    @State private var error = ""
    @State private var pdf: Data?
    @State private var showing = false
    var body: some View {
        Group {
            if loading { ProgressView() }
            else if records.isEmpty { Text(language.t("Žiadne PDF certifikáty", "No PDF certificates", "Žádné PDF certifikáty")).foregroundStyle(.secondary) }
            ForEach(records) { record in
                Button {
                    Task {
                        downloading = true
                        defer { downloading = false }
                        do { pdf = try await client.pdf(id: record.id); showing = true; error = "" }
                        catch { self.error = error.localizedDescription }
                    }
                } label: { Label(record.filename, systemImage: "doc.richtext") }.disabled(downloading)
            }
            if downloading { ProgressView() }
            if !error.isEmpty { Text(error).font(.footnote).foregroundStyle(.red) }
        }
        .task {
            do { records = try await client.certificates(asset: asset) }
            catch { self.error = error.localizedDescription }
            loading = false
        }
        .sheet(isPresented: $showing, onDismiss: { pdf = nil }) {
            NavigationStack {
                if let pdf { PDFPreview(data: pdf).toolbar { ToolbarItem(placement: .cancellationAction) { Button(language.t("Zavrieť", "Close", "Zavřít")) { showing = false } } } }
            }
        }
    }
}

struct GitHubRelease: Decodable {
    struct Asset: Decodable {
        let name: String
        let browser_download_url: String
    }
    let tag_name: String
    let name: String?
    let draft: Bool
    let assets: [Asset]
    var build: Int? {
        guard tag_name.hasPrefix("ios-dev-"), !draft, let name,
              let range = name.range(of: " build ", options: .backwards) else { return nil }
        return Int(name[range.upperBound...])
    }
    var ipa: URL? {
        guard let asset = assets.first(where: { $0.name == "CCK-MC.ipa" }),
              let u = URL(string: asset.browser_download_url),
              u.scheme == "https", u.host == "github.com", u.user == nil,
              u.path == "/B3dsk/Aplication/releases/download/\(tag_name)/CCK-MC.ipa" else { return nil }
        return u
    }
}
struct UpdateSection: View {
    let l: AppLanguage
    @State private var busy = false
    @State private var checked = false
    @State private var release: GitHubRelease?
    @State private var error = ""
    private var installed: Int { Int(Bundle.main.object(forInfoDictionaryKey: "CFBundleVersion") as? String ?? "0") ?? 0 }
    var body: some View {
        Section(l.t("Aktualizácie aplikácie", "App updates", "Aktualizace aplikace")) {
            LabeledContent(l.t("Nainštalovaná verzia", "Installed version", "Nainstalovaná verze"), value: (Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "0.2.2") + " (\(installed))")
            Button(l.t("Skontrolovať aktualizácie", "Check for updates", "Zkontrolovat aktualizace")) { Task { await check() } }.disabled(busy)
            if busy { ProgressView() }
            if let release, let url = release.ipa {
                Text(release.name ?? release.tag_name).font(.footnote)
                Link(destination: url) { Label(l.t("Stiahnuť nový IPA", "Download new IPA", "Stáhnout nové IPA"), systemImage: "arrow.down.circle") }
                Text(l.t("Stiahnutie v Safari. Na inštaláciu použi Sideloadly s rovnakým Apple účtom a Bundle ID.", "Download in Safari. Install using Sideloadly with the same Apple account and bundle ID.", "Stažení v Safari. Instalace přes Sideloadly se stejným Apple účtem a Bundle ID.")).font(.footnote)
            } else if checked && error.isEmpty { Text(l.t("Máš najnovšiu dostupnú verziu.", "You have the latest available version.", "Máš nejnovější dostupnou verzi.")) }
            if !error.isEmpty { Text(error).font(.footnote).foregroundStyle(.red) }
        }
    }
    @MainActor private func check() async {
        busy = true; error = ""; release = nil
        defer { busy = false; checked = true }
        do {
            let url = URL(string: "https://api.github.com/repos/B3dsk/Aplication/releases?per_page=50")!
            var req = URLRequest(url: url); req.timeoutInterval = 15; req.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
            let (data, response) = try await URLSession.shared.data(for: req)
            guard let http = response as? HTTPURLResponse, http.statusCode == 200 else { throw DevError.invalidResponse }
            let candidates = try JSONDecoder().decode([GitHubRelease].self, from: data).filter { ($0.build ?? 0) > installed && $0.ipa != nil }
            release = candidates.max { ($0.build ?? 0) < ($1.build ?? 0) }
        } catch { self.error = error.localizedDescription }
    }
}
