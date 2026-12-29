import Foundation
import SQLite3
import AppKit
import SwiftUI

// Destructive behavior tests only use an isolated synthetic Codex directory.
// The default test run substitutes a move into a temporary folder for Trash.
@MainActor
func verifyDeletion(loc:Locations, index:Index) -> Index {
    let fm = FileManager.default
    let sandbox = URL(fileURLWithPath:fm.currentDirectoryPath).appendingPathComponent("Build/fixture",isDirectory:true)
    precondition(loc.home.resolvingSymlinksInPath().path == sandbox.resolvingSymlinksInPath().path && loc.home != fm.homeDirectoryForCurrentUser)
    let name = "local.SessionTree.Isolated."+UUID().uuidString
    let storage = UserDefaults(suiteName:name)!
    defer { storage.removePersistentDomain(forName:name) }
    let original = Library(loc,storage:storage)
    original.accept(index)
    let restarted = Library(loc,storage:storage)
    precondition(!restarted.remembered.isEmpty && restarted.remembered == original.remembered)
    let root = loc.base.appendingPathComponent("2026-12-28/chat-0").path
    let other = loc.base.appendingPathComponent("2026-12-25/chat-3").path
    let orphan = loc.base.appendingPathComponent("2026-12-17/chat-11").path
    let info = index.sessions[root]!
    let id = info.threadID!
    let targets = loc.managedFolders(info)
    let rootURL = targets[0].0, pictures = targets[1].0, visual = targets[2].0
    let scratch = loc.home.appendingPathComponent("test-"+UUID().uuidString,isDirectory:true)
    try! fm.createDirectory(at:scratch,withIntermediateDirectories:true)
    let file = loc.codex.appendingPathComponent("state_8.sqlite")
    var db: OpaquePointer?
    precondition(sqlite3_open_v2(file.path,&db,SQLITE_OPEN_READWRITE,nil) == SQLITE_OK)
    defer { sqlite3_close(db) }
    func sql(_ cmd:String) {
        precondition(sqlite3_exec(db,cmd,nil,nil,nil) == SQLITE_OK,String(cString:sqlite3_errmsg(db)))
    }
    func scan() -> Index {
        var opts = ScanOptions()
        opts.manual[root] = [loc.home.appendingPathComponent("Desktop/只读文件.txt").path]
        return Scanner(loc,options:opts,remembered:restarted.remembered).scan()
    }
    func stub(_ plan:CleanupPlan,_ selected:Set<String>) -> CleanupResult {
        Cleanup.execute(plan,selected:selected,loc:loc) { _ in fatalError("A blocked request reached filesystem code") }
    }
    precondition(index.sessions[orphan]?.state == .unknown && index.cleanup.isEmpty)
    sql("UPDATE threads SET archived=1 WHERE id='\(id)'")
    let archived = scan()
    precondition(archived.sessions[root]?.state == .archived && archived.cleanup.isEmpty)
    sql("UPDATE threads SET archived=0 WHERE id='\(id)'")
    sql("CREATE TEMP TABLE hold AS SELECT * FROM threads WHERE id='\(id)'")
    sql("DELETE FROM threads WHERE id='\(id)'")
    for folder in [pictures,visual] {
        try! fm.createDirectory(at:folder,withIntermediateDirectories:true)
        try! Data("fixture".utf8).write(to:folder.appendingPathComponent("mock.png"))
    }
    let deleted = scan()
    precondition(deleted.sessions[root]?.deleted == true && deleted.sessions[root]?.name == info.name)
    precondition(deleted.sessions[orphan]?.deleted == false && deleted.cleanup.count == 1)
    let plan = deleted.cleanup[root]!
    let all = Set(plan.folders.map(\.id))
    precondition(plan.folders.count == 3 && all == Set(targets.map{$0.0.path}))
    var f = Filter()
    f.scope = .deleted
    precondition(f.browse(deleted).0.first?.id == root && f.totals(deleted)[.deleted] == 1)
    f.expanded.insert(root)
    precondition(f.browse(deleted).0.contains{ $0.entry.isLinked })
    let embedded = CleanupPlan.prepare(plan.session,loc:loc,catalog:SessionReader.read(loc),
                                       app:rootURL.appendingPathComponent("outputs/Sample.app"))
    precondition(embedded?.folders.contains(where:{$0.area == .session}) == false)
    precondition(stub(plan,[]).error != nil && stub(plan,[loc.home.path]).error != nil)
    let invalid = SessionInfo(workspace:loc.base.path+"/2026-01-01/../bad",threadID:id,name:"bad",updated:Date(),state:.deleted)
    precondition(loc.managedFolders(invalid).isEmpty)
    restarted.accept(deleted)
    restarted.beginCleanup(deleted.entries[root+"/work"]!)
    precondition(restarted.review == nil)
    restarted.beginCleanup(deleted.entries[root]!)
    precondition(restarted.review == plan)
    restarted.cancelCleanup()
    precondition(restarted.review == nil && plan.folders.allSatisfy{ fm.fileExists(atPath:$0.path) })
    sql("INSERT INTO threads SELECT * FROM hold")
    precondition(stub(plan,all).error != nil && scan().cleanup.isEmpty)
    sql("UPDATE threads SET cwd = '/tmp/unrelated' WHERE id='\(id)'")
    precondition(stub(plan,all).error != nil && scan().cleanup.isEmpty)
    sql("DELETE FROM threads WHERE id='\(id)'")
    sql("INSERT INTO threads SELECT '\(UUID().uuidString)',cwd,name,title,source,thread_source,updated_at,0 FROM hold")
    precondition(stub(plan,all).error != nil)
    sql("DELETE FROM threads WHERE id IN (SELECT id FROM threads WHERE cwd=(SELECT cwd FROM hold LIMIT 1) AND thread_source='user')")
    sql("CREATE TABLE IF NOT EXISTS project_roots(path TEXT)")
    sql("INSERT INTO project_roots SELECT cwd||'/work/test' FROM hold")
    precondition(stub(plan,all).error != nil)
    sql("DELETE FROM project_roots")
    sql("BEGIN EXCLUSIVE")
    let locked = scan()
    precondition(!locked.hasDB && locked.cleanup.isEmpty && locked.sessions[root]?.state == .unknown)
    precondition(stub(plan,all).error != nil)
    sql("ROLLBACK")
    let archiveURL = loc.codex.appendingPathComponent("archived_sessions/rollout-test-"+id+".jsonl")
    try! fm.createDirectory(at:archiveURL.deletingLastPathComponent(),withIntermediateDirectories:true)
    try! Data().write(to:archiveURL)
    precondition(stub(plan,all).error != nil && scan().cleanup.isEmpty)
    try! fm.moveItem(at:archiveURL,to:scratch.appendingPathComponent("archived"))
    let displaced = scratch.appendingPathComponent("displaced")
    try! fm.moveItem(at:rootURL,to:displaced)
    try! fm.createSymbolicLink(at:rootURL,withDestinationURL:loc.home.appendingPathComponent("Desktop"))
    precondition(stub(plan,all).error != nil && scan().cleanup[root]?.folders.contains(where:{$0.area == .session}) != true)
    try! fm.moveItem(at:rootURL,to:scratch.appendingPathComponent("link"))
    try! fm.createDirectory(at:rootURL,withIntermediateDirectories:false)
    precondition(stub(plan,all).error != nil && scan().cleanup[root] == nil)
    try! fm.moveItem(at:rootURL,to:scratch.appendingPathComponent("replaced"))
    try! fm.moveItem(at:displaced,to:rootURL)
    let offline = loc.codex.appendingPathComponent("state_999.sqlite")
    try! Data("unreadable".utf8).write(to:offline)
    precondition(!scan().hasDB && scan().cleanup.isEmpty && stub(plan,all).error != nil)
    try! fm.moveItem(at:offline,to:scratch.appendingPathComponent("invalid"))
    let result = Cleanup.execute(plan,selected:[pictures.path],loc:loc) { u in
        try fm.moveItem(at:u,to:scratch.appendingPathComponent("Trash"))
    }
    precondition(result.error == nil && result.moved == [pictures.path])
    precondition(!fm.fileExists(atPath:pictures.path) && fm.fileExists(atPath:root+"/outputs/访谈纪要.md"))
    precondition(fm.fileExists(atPath:loc.home.appendingPathComponent("Desktop/只读文件.txt").path))
    precondition(scan().cleanup[root]?.folders.count == 2)
    try! fm.moveItem(at:scratch.appendingPathComponent("Trash"),to:pictures)
    let failed = Cleanup.execute(plan,selected:all,loc:loc) { _ in throw CocoaError(.fileWriteNoPermission) }
    precondition(failed.moved.isEmpty && failed.error != nil && fm.fileExists(atPath:root))
    var count = 0
    let partial = Cleanup.execute(plan,selected:all,loc:loc) { u in
        count += 1
        if count == 2 { throw CocoaError(.fileWriteNoPermission) }
        try fm.moveItem(at:u,to:scratch.appendingPathComponent("Partial"))
    }
    precondition(count == 2 && partial.moved == [root] && partial.error != nil && fm.fileExists(atPath:pictures.path))
    try! fm.moveItem(at:scratch.appendingPathComponent("Partial"),to:rootURL)
    let second = index.sessions[other]!
    let otherID = second.threadID!
    sql("DELETE FROM threads WHERE id='\(otherID)'")
    try! fm.moveItem(at:URL(fileURLWithPath:other),to:scratch.appendingPathComponent("removed-root"))
    let hints = ["electron-owner-value:thread-workspace-root-hints:test":[otherID:loc.base.path],
                 "electron-owner-value:thread-projectless-output-directories:test":[otherID:other+"/outputs"]]
    let hintURL = loc.codex.appendingPathComponent(".codex-global-state.json")
    try! JSONSerialization.data(withJSONObject:hints).write(to:hintURL)
    let boot = Scanner(loc).scan()
    precondition(boot.cleanup[other]?.folders.map(\.area) == [.image] && boot.entries[other]?.count == 1)
    precondition(boot.cleanup[root] == nil)
    let final = scan()
    precondition(final.cleanup.count == 2 && final.sessions[other]?.name == second.name)
    print("PASS deletion detection, remembered titles after restart, fallback hints, archives, unreadable DB, moved/shared/project roots, symlink, directory swaps, review, cancel, selective moves, partial failure protection, external files")
    return final
}
