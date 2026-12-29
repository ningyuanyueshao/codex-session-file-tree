import SwiftUI
import QuickLookUI
import ImageIO

struct QuickLook: NSViewRepresentable {
    let item: Entry
    func makeNSView(context:Context) -> QLPreviewView {
        let view = QLPreviewView(frame:.zero,style:.normal)!
        view.autostarts = false
        view.previewItem = item.url as NSURL
        return view
    }
    func updateNSView(_ view: QLPreviewView,context:Context) {
        if view.previewItem?.previewItemURL != item.url { view.previewItem = item.url as NSURL }
    }
    static func dismantleNSView(_ view:QLPreviewView,coordinator:()) { view.close() }
}

struct SourceText: NSViewRepresentable {
    let text: String
    let size: CGFloat
    func makeNSView(context:Context) -> NSScrollView {
        let container = NSTextView.scrollableTextView()
        container.hasVerticalScroller = true
        container.hasHorizontalScroller = false
        container.drawsBackground = false
        container.autohidesScrollers = true
        if let view = container.documentView as? NSTextView {
            view.isEditable = false
            view.isRichText = false
            view.isSelectable = true
            view.textContainerInset = NSSize(width:7,height:10)
            view.drawsBackground = false
            view.font = .monospacedSystemFont(ofSize:size,weight:.regular)
            view.textColor = .labelColor
            view.textContainer?.widthTracksTextView = true
            view.textContainer?.lineBreakMode = .byCharWrapping
        }
        return container
    }
    func updateNSView(_ container: NSScrollView,context:Context) {
        guard let view = container.documentView as? NSTextView, view.string != text else { return }
        view.string = text
        view.scrollToBeginningOfDocument(nil)
    }
}
enum ReadPreview {
    static func snippet(_ url: URL, max: Int) -> String? {
        guard let handle = try? FileHandle(forReadingFrom:url) else { return nil }
        defer { try? handle.close() }
        guard let raw = try? handle.read(upToCount:max+1), !raw.isEmpty else { return nil }
        let chunk = raw.prefix(max)
        if chunk.starts(with:[0xFF,0xFE]) || chunk.starts(with:[0xFE,0xFF]) { return String(data:chunk,encoding:.utf16) }
        if chunk.contains(0) { return nil }
        let s = String(decoding:chunk,as:UTF8.self)
        if s.prefix(200).filter({ $0 == "\u{fffd}" }).count > 4 { return nil }
        return raw.count <= max ? s : s+"\n\n… 仅显示开头部分，打开原文件可查看全文。"
    }
    static func thumbnail(_ url: URL, pixels: Int) -> CGImage? {
        guard let source = CGImageSourceCreateWithURL(url as CFURL,nil) else { return nil }
        let opts: [CFString:Any] = [kCGImageSourceThumbnailMaxPixelSize:pixels,kCGImageSourceCreateThumbnailWithTransform:true,kCGImageSourceCreateThumbnailFromImageAlways:true,kCGImageSourceShouldCacheImmediately:true]
        return CGImageSourceCreateThumbnailAtIndex(source,0,opts as CFDictionary)
    }
}
struct FilePreview: View {
    let e: Entry
    var large = false
    @State private var text: String?
    @State private var picture: CGImage?
    @State private var done = false
    var supported: Bool { ["pdf","pages","docx","doc","pptx","ppt","xlsx","xls","numbers","key","rtf","mp4","mov","m4a","mp3","wav","webm","epub"].contains(e.ext) }
    var body: some View {
        ZStack {
            Color.panel.opacity(0.52)
            if e.alias || e.directory { fallback }
            else if let text { SourceText(text:text,size:large ? 14 : 11.5) }
            else if let picture {
                Image(decorative:picture,scale:1).resizable().scaledToFit().padding(large ? 8 : 0)
            }
            else if supported { QuickLook(item:e) }
            else if !done { ProgressView().controlSize(.small) }
            else { fallback }
        }.task(id:e) {
            text = nil; picture = nil; done = false
            guard !e.directory,!e.alias,!supported else { return }
            let url = e.url
            let limit = large ? 512*1024 : 36*1024
            if e.kind == .image {
                let side = large ? 2300 : 800
                let img = await Task.detached(priority:.userInitiated) { ReadPreview.thumbnail(url,pixels:side) }.value
                if !Task.isCancelled { picture = img }
            } else if !["app","pkg","dmg","sqlite","db","framework","bundle","jar"].contains(e.ext) && ![FileType.archive,.media].contains(e.kind) {
                let snippet = await Task.detached(priority:.userInitiated) { ReadPreview.snippet(url,max:limit) }.value
                if !Task.isCancelled { text = snippet }
            }
            done = true
        }
    }
    var fallback: some View {
        VStack(spacing:12) {
            Image(nsImage:NSWorkspace.shared.icon(forFile:e.path)).resizable().scaledToFit().frame(width:65,height:65)
            Text(e.alias ? "符号链接" : e.size == 0 ? "空文件" : e.description).font(.system(size:12)).foregroundStyle(.secondary)
        }
    }
}
struct PreviewSheet: View {
    @ObservedObject var model: Library
    let entry: Entry
    @Environment(\.dismiss) var close
    var body: some View {
        VStack(spacing:0) {
            HStack {
                EntryBadge(e:entry)
                Text(entry.name).font(.headline).lineLimit(1).truncationMode(.middle)
                Spacer()
                ToolButton(image:"folder",hint:"在 Finder 中显示") { model.locate(entry) }
                Button("完成") { close() }.keyboardShortcut(.cancelAction)
            }.padding(14)
            Divider()
            FilePreview(e:entry,large:true)
        }.frame(minWidth:540,idealWidth:800,minHeight:400,idealHeight:580)
    }
}
