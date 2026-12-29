import Foundation
import Darwin

// The tree is intentionally lazy. Count files separately so a collapsed folder,
// a package, or a search filter never changes the result.
struct StorageSource: Equatable, Sendable {
    let folders: [String]
    let identity: String?

    init(_ session: SessionInfo, _ loc: Locations, previous:[String] = []) {
        var paths = [String]()
        if loc.isWorkspace(session.workspace) { paths.append(session.workspace) }
        paths += previous.filter { loc.isWorkspace($0) }
        paths += loc.attachments(session).map { $0.0.path }
        folders = paths
        identity = session.folderIdentity
    }
}

struct LargeFile: Equatable, Sendable {
    let path: String
    let bytes: Int64
    var name: String { (path as NSString).lastPathComponent }
}

struct DiskUsage: Sendable {
    let source: StorageSource
    var allocated: Int64 = 0
    var folderBytes = [String:Int64]()
    var logical: Int64 = 0
    var files = 0
    var largest = [LargeFile]()
    var partial = false
    var measured = Date()

    private struct FileID: Hashable {
        let device: dev_t
        let inode: ino_t
    }

    // st_blocks is expressed in 512-byte units. Rank by the file size a user
    // sees in Finder, even for a sparse file with few allocated blocks.
    private mutating func record(_ info: stat, _ path: String) {
        files += 1
        let bytes = info.st_size
        allocated += info.st_blocks * 512
        logical += bytes
        if largest.count == 5 && largest[4].bytes > bytes { return }
        let item = LargeFile(path:path, bytes:bytes)
        let position = largest.firstIndex { bytes > $0.bytes || (bytes == $0.bytes && path < $0.path) } ?? largest.count
        if position < 5 {
            largest.insert(item, at:position)
            if largest.count > 5 { largest.removeLast() }
        }
    }

    static func measure(_ source: StorageSource) -> DiskUsage {
        var usage = DiskUsage(source:source)
        var links = Set<FileID>()
        func visit(_ path: String, depth: Int) {
            if Task.isCancelled { return }
            // Neither the root nor any intermediate component may redirect
            // into an external directory. Missing attachment roots are normal.
            let fd = open(path, O_RDONLY | O_DIRECTORY | O_NOFOLLOW_ANY | O_CLOEXEC)
            guard fd >= 0 else {
                if depth > 0 || errno != ENOENT { usage.partial = true }
                return
            }
            guard let stream = fdopendir(fd) else {
                close(fd)
                usage.partial = true
                return
            }
            defer { closedir(stream) }
            while !Task.isCancelled {
                errno = 0
                guard let child = readdir(stream) else {
                    if errno != 0 { usage.partial = true }
                    break
                }
                let name = withUnsafeBytes(of:&child.pointee.d_name) { raw in
                    String(validatingUTF8:raw.baseAddress!.assumingMemoryBound(to:CChar.self))
                }
                guard let name else { usage.partial = true; continue }
                if name == "." || name == ".." { continue }
                var info = stat()
                guard fstatat(fd, name, &info, AT_SYMLINK_NOFOLLOW) == 0 else {
                    usage.partial = true
                    continue
                }
                switch info.st_mode & S_IFMT {
                case S_IFDIR:
                    if depth < 192 { visit(path + "/" + name, depth:depth+1) }
                    else { usage.partial = true }
                case S_IFREG:
                    if info.st_nlink > 1 && !links.insert(FileID(device:info.st_dev, inode:info.st_ino)).inserted { continue }
                    usage.record(info, path + "/" + name)
                default: continue
                }
            }
        }
        for folder in source.folders {
            let before = usage.allocated
            visit(folder, depth:0)
            usage.folderBytes[folder] = usage.allocated - before
        }
        usage.measured = Date()
        return usage
    }
}
