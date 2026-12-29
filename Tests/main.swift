import AppKit
import SwiftUI
import Foundation
@MainActor
func test() {
    let dir = URL(fileURLWithPath:CommandLine.arguments[1],isDirectory:true).standardizedFileURL
    let locations = Locations(home:dir)
    let index = Scanner(locations).scan()
    let session = locations.base.appendingPathComponent("2026-12-28/chat-0",isDirectory:true).path
    let work = session+"/work"
    precondition(index.roots.count == 13 && index.hasHistory && index.hasDB)
    precondition(index.sessions[session]?.name == "整理访谈记录与自动化脚本")
    precondition(index.entries[work+"/.hidden.py"] == nil)
    precondition(index.entries[work+"/cache"]?.lazyFolder == true)
    precondition(index.entries[work+"/alias"]?.alias == true && index.entries[work+"/alias"]?.directory == false)
    let writes = index.entries.values.filter(\.isLinked)
    print("external",writes.map { ($0.name,$0.missing,$0.origin!.rawValue) })
    precondition(writes.count == 2 && writes.contains{ $0.missing && $0.origin == .changed } && writes.contains{ !$0.missing && $0.origin == .inferred })
    var workspaceOnly = index.sessions[session]!
    workspaceOnly.threadID = nil
    let usage = DiskUsage.measure(StorageSource(workspaceOnly,locations))
    precondition(!usage.partial && usage.files == 7 && usage.largest.count == 5)
    precondition(usage.largest.first?.name == "clean_notes.py" && usage.largest.allSatisfy { $0.path.hasPrefix(session+"/") })
    var f = Filter()
    precondition(f.browse(index).1 == 13)
    f.showAutomation = false
    precondition(f.browse(index).1 == 12)
    f.showEmpty = true
    precondition(f.browse(index).1 == 12)
    f.text = "整理 访谈纪要.md"
    precondition(f.browse(index).0.filter{ $0.entry.name == "访谈纪要.md" }.count == 2)
    f.text = "关键词.py"
    precondition(f.browse(index).0.count == 2)
    f.text = ""; f.scope = .outside
    precondition(f.browse(index).1 == 2)
    precondition(index.entries.values.contains(where:{ $0.area == .image && !$0.directory }))
    var options = ScanOptions()
    options.opened = [work+"/cache"]; options.includeHidden = true
    options.manual = [session:[dir.appendingPathComponent("Desktop/自选文件夹").path]]
    options.ignored = [session:[dir.appendingPathComponent("Desktop/已移动.txt").path]]
    options.opened.insert(session+"\u{1f}"+options.manual[session]![0])
    let updated = Scanner(locations,options:options).scan()
    precondition(updated.entries[work+"/.hidden.py"] != nil && updated.entries[work+"/cache/slow.py"] != nil)
    precondition(updated.entries.values.filter{ $0.area == .outside && $0.name == "笔记.md" }.count == 1)
    precondition(!updated.entries.values.contains(where:{ $0.missing }))
    let parser = WriteParser(loc:locations)
    let examples:[(String,Set<String>)] = [
        ("ls /tmp/a; cat /tmp/b",[]),
        ("cat > '/tmp/测试 1.py' <<'PY'\ncat > /tmp/bad\nPY",["/tmp/测试 1.py"]),
        ("python3 - <<'PY'\nPath('/tmp/data.md').write_text('a')\nopen('/tmp/in','r')\nPY",["/tmp/data.md"]),
        ("swiftc main.swift -o /tmp/App && cp report.csv /tmp/copy.csv",["/tmp/App","/tmp/copy.csv"]),
        ("cat work/a > outputs/b; touch /tmp/demo.py",["/tmp/demo.py"]),
        ("echo hi >/dev/null 2>&1",[])]
    for (c,expected) in examples { precondition(parser.destinations(c,cwd:session) == expected,c) }
    print("PASS fixture, title, fallback, duplicate names, external detection, lazy folders, symlinks, filters, manual links, script parsing")
    if CommandLine.arguments.count < 3 {
        _ = verifyDeletion(loc:locations,index:index)
        return
    }
    let app = NSApplication.shared
    app.setActivationPolicy(.accessory)
    app.finishLaunching()
    let suite = "local.SessionTree.Scratch."+UUID().uuidString
    let defaults = UserDefaults(suiteName:suite)!
    defer { defaults.removePersistentDomain(forName:suite) }
    let model = Library(locations,storage:defaults)
    model.accept(index)
    let controller = WindowController(model:model)
    controller.demo = true
    let window = controller.buildWindow()
    window.appearance = NSAppearance(named:.aqua)
    window.makeKeyAndOrderFront(nil)
    window.makeFirstResponder(nil)
    let dest = URL(fileURLWithPath:CommandLine.arguments[2],isDirectory:true)
    func pump(_ t:TimeInterval) { RunLoop.main.run(until:Date(timeIntervalSinceNow:t)) }
    func capture(_ label:String) {
        pump(0.55)
        let view = window.contentView!
        view.layoutSubtreeIfNeeded()
        let bounds = view.bounds
        let rep = view.bitmapImageRepForCachingDisplay(in:bounds)!
        view.cacheDisplay(in:bounds,to:rep)
        let data = rep.representation(using:.png,properties:[:])!
        try! data.write(to:dest.appendingPathComponent(label+".png"))
    }
    capture("home")
    model.beginManagement(index.entries[session]!)
    pump(0.65)
    let manage = window.attachedSheet!.contentView!
    let preview = manage.bitmapImageRepForCachingDisplay(in:manage.bounds)!
    manage.cacheDisplay(in:manage.bounds,to:preview)
    try! preview.representation(using:.png,properties:[:])!.write(to:dest.appendingPathComponent("manage.png"))
    precondition(model.management?.session.threadID == index.sessions[session]?.threadID)
    model.management = nil
    pump(0.45)
    precondition(window.attachedSheet == nil && FileManager.default.fileExists(atPath:session))
    precondition(model.usage[session]?.logical == DiskUsage.measure(StorageSource(index.sessions[session]!, locations)).logical)
    model.changeAuto()
    model.go(.automation)
    precondition(model.count == 1 && model.badges[.automation] == 1 && model.badges[.tree] == 12)
    let scheduled = model.current!
    model.reveal(scheduled,expand:true)
    precondition(model.scope == .automation && model.lines.count > 1)
    capture("automation")
    model.changeAuto()
    model.go(.tree)
    model.reveal(index.entries[work+"/clean_notes.py"]!)
    capture("script")
    model.go(.outside)
    window.appearance = NSAppearance(named:.darkAqua)
    window.setContentSize(NSSize(width:980,height:610))
    capture("links")
    model.go(.tree); model.search = "访谈纪要"
    pump(0.4)
    precondition(model.lines.filter{ $0.entry.name == "访谈纪要.md" }.count == 2)
    model.search = ""
    pump(0.25)
    window.setContentSize(NSSize(width:1190,height:758))
    window.appearance = NSAppearance(named:.aqua)
    let deleted = verifyDeletion(loc:locations,index:index)
    model.accept(deleted,manual:true)
    model.go(.deleted)
    model.expandRoots()
    model.selected = session
    model.toast = ""
    capture("deleted")
    model.beginCleanup(deleted.entries[session]!)
    pump(0.6)
    let sheet = window.attachedSheet!
    let sheetView = sheet.contentView!
    let image = sheetView.bitmapImageRepForCachingDisplay(in:sheetView.bounds)!
    sheetView.cacheDisplay(in:sheetView.bounds,to:image)
    try! image.representation(using:.png,properties:[:])!.write(to:dest.appendingPathComponent("confirm.png"))
    model.cancelCleanup()
    pump(0.45)
    precondition(window.attachedSheet == nil && FileManager.default.fileExists(atPath:session))
    window.orderOut(nil)
    print("PASS interface and search")
}
MainActor.assumeIsolated { test() }
