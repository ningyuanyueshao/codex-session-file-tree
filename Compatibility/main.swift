import Foundation

// Run against an isolated copy of the upstream fixture, before deletion tests.
struct Scenario: Decodable {
    let scope: String
    let search: String?
    let hideAutomation: Bool?
    let showEmpty: Bool?
    let count: Int
    let files: Int?
}

let home = URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true)
if CommandLine.arguments.count > 2 {
    let phase = CommandLine.arguments[2]
    precondition(home.path == URL(fileURLWithPath:FileManager.default.currentDirectoryPath).appendingPathComponent("Build/fixture").path)
    let file = home.appendingPathComponent("remembered.json")
    var past = [String:SessionInfo]()
    if phase != "multi-initial" && phase != "multi-hint" {
        past = try JSONDecoder().decode([String:SessionInfo].self,from:Data(contentsOf:file))
    }
    let scan = Scanner(Locations(home:home),remembered:past).scan()
    var view = Filter()
    let (rows,total) = view.browse(scan)
    precondition(scan.bases.count == 3 && scan.cleanup.isEmpty)
    let first = home.appendingPathComponent("Documents/Codex/2026-06-25/same").path
    let second = home.appendingPathComponent("Archive/Codex/2026-06-25/same").path
    let key = second + "/outputs/kept.txt"
    var loc = Locations(home:home)
    loc.extraBases.formUnion(scan.bases.dropFirst())
    let moved = home.appendingPathComponent("Documents/Codex/2026-06-25/moved").path
    if ["multi-moved","multi-hint","multi-protected","multi-reused"].contains(phase) {
        let current = scan.sessions[moved]!
        let blocked = phase == "multi-protected" || phase == "multi-reused"
        precondition(scan.hasDB && scan.statusReliable && total == (blocked ? 6 : 5))
        let targets = CleanupPlan.candidates(current,loc:loc,catalog:SessionReader.read(loc))
        precondition(!targets.contains { $0.path == second })
        if blocked {
            precondition(scan.entries[second]?.isRoot == true && scan.sessions[second]?.threadID == nil)
            precondition(scan.otherWorkspaces(moved).isEmpty)
        } else {
            precondition(scan.entries[second]?.parent == moved && scan.entries[second]?.isRoot == false)
            precondition(scan.entries[key]?.root == moved && current.name == "再次改名" && scan.entries[moved]?.count == 2)
            let source = StorageSource(current,loc,previous:scan.otherWorkspaces(moved))
            precondition(DiskUsage.measure(source).logical == 9)
            view.text = "再次改名 kept.txt"
            let (hits,found) = view.browse(scan)
            precondition(found == 1 && hits.last?.id == key)
        }
        print("PASS \(phase)")
        exit(0)
    }
    precondition(scan.hasDB && scan.statusReliable && total == 5 && view.totals(scan)[.tree] == 5)
    let title = phase == "multi-initial" ? "同名" : phase == "multi-renamed" ? "首次改名" : "再次改名"
    precondition(scan.sessions[first]?.name == "同名" && scan.sessions[second]?.name == title)
    precondition(scan.sessions[first]?.threadID != scan.sessions[second]?.threadID)
    precondition(scan.entries[key]?.root == second)
    func usage(_ session:SessionInfo) -> DiskUsage { DiskUsage.measure(StorageSource(session,loc)) }
    let report = usage(scan.sessions[first]!)
    precondition(!report.partial && report.files == 7 && report.logical == 30035 && report.allocated > 0)
    precondition(report.largest.map(\.bytes) == [12000,6000,5000,4000,3000])
    precondition(usage(scan.sessions[second]!).logical == 6)
    precondition(usage(scan.sessions.values.first { $0.linkOnly }!).logical == 6)
    let empty = usage(scan.sessions.values.first { $0.name == "空会话" }!)
    precondition(empty.allocated == 0 && empty.largest.isEmpty && !empty.partial)
    view.text = title + " kept.txt"
    let (matches,count) = view.browse(scan)
    precondition(count == 1 && matches.last?.id == key)
    precondition(rows.contains { scan.title($0.entry) == "空会话" && $0.entry.count == 0 })
    precondition(scan.entries.values.contains { $0.name == "proof.png" && scan.sessions[$0.root]?.linkOnly == true })
    precondition(scan.entries.values.contains { $0.name == "paired.md" })
    precondition(!scan.entries.values.contains { $0.name == "excluded.txt" })
    if phase != "multi-initial" { precondition(past[second]?.threadID == scan.sessions[second]?.threadID) }
    try JSONEncoder().encode(scan.observed).write(to:file)
    print("PASS \(phase)")
    exit(0)
}
let data = try Data(contentsOf: URL(fileURLWithPath: "Compatibility/browse.json"))
let cases = try JSONDecoder().decode([Scenario].self, from: data)
let index = Scanner(Locations(home: home)).scan()
let scopes = Dictionary(uniqueKeysWithValues: Scope.allCases.map { (String(describing: $0), $0) })
precondition(Set(cases.map(\.scope)) == Set(scopes.keys))
for test in cases {
    var filter = Filter()
    filter.scope = scopes[test.scope]!
    filter.showAutomation = !(test.hideAutomation ?? false)
    filter.showEmpty = test.showEmpty ?? false
    filter.text = test.search ?? ""
    let (rows, count) = filter.browse(index)
    precondition(count == test.count, "\(test): \(count)")
    if let files = test.files {
        precondition(rows.filter { !$0.entry.directory }.count == files, "\(test)")
    }
    if filter.text.isEmpty {
        precondition(filter.totals(index)[filter.scope, default: 0] == count, "\(test)")
    }
}
print("PASS \(cases.count) shared browsing scenarios")
