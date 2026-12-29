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
