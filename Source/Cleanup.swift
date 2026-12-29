import Foundation
import Darwin

// Only the three directories derived from a validated workspace and UUID
// may be proposed. Linked files and children never become deletion targets.
struct CleanupFolder: Hashable, Sendable, Identifiable {
    let path: String
    let area: Area
    let device: Int32
    let inode: UInt64
    let birth: Int
    let nanos: Int
    var id:String { path }
    var fingerprint:String { "\(inode).\(birth).\(nanos)" }
    var label:String { area == .session ? "会话目录（含 work 和 outputs）" : area.rawValue }
    var url:URL { URL(fileURLWithPath:path,isDirectory:true) }
    static func inspect(_ url:URL, area:Area) -> CleanupFolder? {
        let path = url.path
        guard !path.contains("\0"), url.standardizedFileURL.path == path,
              url.resolvingSymlinksInPath().path == path else { return nil }
        var info = stat()
        guard lstat(path,&info) == 0, (info.st_mode & S_IFMT) == S_IFDIR else { return nil }
        return CleanupFolder(path:path,area:area,device:info.st_dev,inode:info.st_ino,
                             birth:info.st_birthtimespec.tv_sec,nanos:info.st_birthtimespec.tv_nsec)
    }
}
struct CleanupPlan: Identifiable, Sendable, Equatable {
    let session:SessionInfo
    let folders:[CleanupFolder]
    var id:String { session.workspace }
    static func prepare(_ session:SessionInfo,loc:Locations,catalog:SessionCatalog,
                        app:URL = Bundle.main.bundleURL) -> CleanupPlan? {
        guard session.deleted, catalog.isDeleted(session),session.stillOwnsDirectory else { return nil }
        let targets = candidates(session,loc:loc,catalog:catalog,app:app)
        return targets.isEmpty ? nil : CleanupPlan(session:session,folders:targets)
    }

    // Preview only. Execution still requires the post-delete checks in prepare.
    static func candidates(_ session: SessionInfo, loc: Locations, catalog: SessionCatalog,
                           app: URL = Bundle.main.bundleURL) -> [CleanupFolder] {
        let owner = session.canOpen ? session.threadID : nil
        guard session.stillOwnsDirectory, !catalog.uncertain.contains(session.workspace),
              !catalog.protected(session.workspace, excluding:owner) else { return [] }
        let bundle = app.resolvingSymlinksInPath().path.lowercased()
        var targets = [CleanupFolder]()
        for (url,area) in loc.managedFolders(session) {
            let key = url.path.lowercased()
            guard !catalog.protected(url.path, excluding:owner), bundle != key, !bundle.hasPrefix(key+"/"),
                  let folder = CleanupFolder.inspect(url,area:area) else { continue }
            if area != .session {
                guard let names = try? FileManager.default.contentsOfDirectory(atPath:url.path),
                      names.contains(where:{ $0 != ".DS_Store" }) else { continue }
            }
            targets.append(folder)
        }
        return targets
    }
}

struct CleanupResult: Sendable {
    var moved = [String]()
    var error:String?
}
enum Cleanup {
    /// Called only from the review sheet's explicit destructive action.
    /// Fail closed if either the owner or the folder changes before confirmation.
    static func execute(_ plan:CleanupPlan, selected:Set<String>,loc:Locations,
                        move:(URL) throws -> Void = { url in
                            try FileManager.default.trashItem(at:url,resultingItemURL:nil)
                        }) -> CleanupResult {
        var outcome = CleanupResult()
        let chosen = plan.folders.filter { selected.contains($0.path) }
        let changed = "会话状态或目录已变化，或当前无法核实归属。已停止清理，请刷新后核对。"
        guard !chosen.isEmpty, chosen.count == selected.count,
              let fresh = CleanupPlan.prepare(plan.session,loc:loc,catalog:SessionReader.read(loc)),
              chosen.allSatisfy(fresh.folders.contains) else {
            outcome.error = changed; return outcome
        }
        for item in chosen {
            let catalog = SessionReader.read(loc)
            guard catalog.isDeleted(plan.session),!catalog.protected(item.path),
                  CleanupFolder.inspect(item.url,area:item.area) == item else {
                outcome.error = changed; break
            }
            do {
                try move(item.url)
                outcome.moved.append(item.path)
            } catch {
                outcome.error = "无法将“\(item.label)”移到废纸篓。\n\(error.localizedDescription)\n\(item.path)"
                break
            }
        }
        return outcome
    }
}
