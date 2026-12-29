import SwiftUI
import AppKit

struct MainWindow: View {
    @ObservedObject var model: Library
    @FocusState private var focused: Bool
    var body: some View {
        HStack(spacing:0) {
            Sidebar(model:model)
            Divider()
            VStack(alignment:.leading,spacing:0) {
                toolbar
                Divider()
                HStack(spacing:0) {
                    FileTree(model:model)
                    if model.inspector {
                        Divider()
                        if let e = model.current { Inspector(model:model,e:e).id(e.id) }
                        else {
                            VStack(spacing:11) {
                                Image(systemName:"sidebar.right").font(.system(size:28,weight:.light))
                                Text("选择会话或文件查看详情").font(.system(size:12))
                            }.foregroundStyle(.secondary).frame(width:294).frame(maxHeight:.infinity).background(Color.panel.opacity(0.46))
                        }
                    }
                }
            }
        }
        .frame(minWidth:974,minHeight:580)
        .background(Color.page)
        .ignoresSafeArea()
        .overlay(alignment:.bottom) { toast }
        .onChange(of:model.wantSearch) { _, new in focused = new }
        .onChange(of:focused) { _, new in model.wantSearch = new }
        .sheet(item:$model.preview) { e in PreviewSheet(model:model,entry:e) }
        .sheet(item:$model.review) { plan in CleanupReview(model:model,plan:plan) }
        .sheet(item:$model.management) { plan in ThreadReview(model:model,plan:plan) }
        .alert("无法完成操作",isPresented:Binding(get:{ model.problem != nil },set:{ if !$0 { model.problem = nil } })) {
            Button("好",role:.cancel) { model.problem = nil }
        } message: { Text(model.problem ?? "") }
    }
    @ViewBuilder var toast: some View {
        if !model.toast.isEmpty {
            Text(model.toast).font(.system(size:12.5,weight:.medium)).foregroundStyle(.white)
                .padding(.horizontal,16).padding(.vertical,9)
                .background(Color.black.opacity(0.80),in:Capsule()).shadow(radius:6,y:2).padding(.bottom,44)
                .allowsHitTesting(false)
        }
    }
    var toolbar: some View {
        HStack(spacing:10) {
            Text(model.filter.label(model.scope)).font(.system(size:20,weight:.semibold)).lineLimit(1)
            Spacer(minLength:8)
            HStack(spacing:7) {
                Image(systemName:"magnifyingglass").font(.system(size:14)).foregroundStyle(.secondary)
                TextField("搜索会话、日期或路径",text:$model.search)
                    .font(.system(size:13)).textFieldStyle(.plain).focused($focused)
                    .onSubmit { focused = false }
                    .onExitCommand { model.search = ""; focused = false }
                if model.search.isEmpty && !focused {
                    Text("⌘F").font(.system(size:11,weight:.medium)).foregroundStyle(.secondary)
                } else {
                    Button { model.search = ""; focused = false } label: { Image(systemName:"xmark.circle.fill").foregroundStyle(.secondary) }.buttonStyle(.plain).help("清空搜索")
                }
            }.padding(.horizontal,10).frame(minWidth:205,idealWidth:315,maxWidth:365).frame(height:33)
            .background(Color.primary.opacity(0.045),in:RoundedRectangle(cornerRadius:8))
            .overlay(RoundedRectangle(cornerRadius:8).stroke(focused ? Color.action.opacity(0.64) : Color.divider,lineWidth:focused ? 1.5 : 0.5))
            ToolButton(image:"arrow.clockwise",hint:"刷新索引（⌘R）") { model.refresh(manual:true,queue:true) }
            settings
            Divider().frame(height:19)
            ToolButton(image:"sidebar.right",hint:"显示或隐藏详情（⌘I）",active:model.inspector) { model.inspector.toggle() }
        }.padding(.leading,23).padding(.trailing,17).frame(height:69)
    }
    var settings: some View {
        Menu {
            Section("会话管理") {
                Button("选择 Codex 命令行程序…") { model.chooseCLI() }
                Button("恢复自动查找 Codex") { model.resetCLI() }
            }
            Section("浏览") {
                Toggle("显示空文件夹和未匹配的空目录",isOn:Binding(get:{model.filter.showEmpty},set:{_ in model.changeEmpty()}))
                Toggle("其他分类也显示定时任务",isOn:Binding(get:{model.filter.showAutomation},set:{_ in model.changeAuto()}))
                Toggle("显示隐藏文件",isOn:Binding(get:{model.options.includeHidden},set:{_ in model.changeHidden()}))
                Toggle("扫描全部依赖（较慢）",isOn:Binding(get:{model.options.includeAll},set:{_ in model.changeDeep()}))
            }
            Section("外部文件") {
                Toggle("识别外部写入",isOn:Binding(get:{model.options.findExternal},set:{_ in model.changeExternal()}))
                if let e = model.current {
                    Button("关联外部文件或文件夹…") { model.choose(e) }
                }
                if model.options.ignored.values.contains(where:{ !$0.isEmpty }) {
                    Button("恢复已忽略的自动关联") { model.restoreIgnored() }
                }
            }
        } label: {
            Image(systemName:"slider.horizontal.3").font(.system(size:15,weight:.medium)).foregroundStyle(.secondary).frame(width:23,height:28)
        }.menuStyle(.borderlessButton).menuIndicator(.hidden).fixedSize().help("收录范围和显示选项")
    }
}

@MainActor
final class WindowController: NSObject,NSApplicationDelegate,NSWindowDelegate {
    let model: Library
    var window: NSWindow!
    private var monitor: Any?
    private var timer: Timer?
    var demo = false
    init(model:Library) { self.model = model }
    func buildWindow() -> NSWindow {
        let flags: NSWindow.StyleMask = [.titled,.closable,.miniaturizable,.resizable,.fullSizeContentView]
        let size = NSSize(width:1190,height:758)
        let w = NSWindow(contentRect:NSRect(origin:.zero,size:size),styleMask:flags,backing:.buffered,defer:false)
        w.isReleasedWhenClosed = false
        w.title = "会话文件树"
        w.titleVisibility = .hidden
        w.titlebarAppearsTransparent = true
        w.isMovableByWindowBackground = true
        w.backgroundColor = .textBackgroundColor
        w.tabbingMode = .disallowed
        w.contentView = NSHostingView(rootView: MainWindow(model:model))
        w.contentMinSize = NSSize(width:974,height:580)
        w.setContentSize(size)
        w.center()
        if !demo { w.setFrameAutosaveName("SessionTreeWindow.v1") }
        w.delegate = self
        return w
    }
    func applicationDidFinishLaunching(_ notification: Notification) {
        makeMenu()
        window = buildWindow()
        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps:true)
        window.makeFirstResponder(nil)
        model.refresh()
        timer = Timer.scheduledTimer(withTimeInterval:10,repeats:true) { [weak self] _ in
            Task { @MainActor in
                guard let self, NSApp.isActive, self.window.isVisible, self.model.preview == nil, !self.model.options.includeAll else { return }
                self.model.refresh()
            }
        }
        monitor = NSEvent.addLocalMonitorForEvents(matching:.keyDown) { [weak self] event in
            guard let self else { return event }
            return self.key(event)
        }
    }
    func applicationDidBecomeActive(_ notification: Notification) {
        if model.loaded && !model.options.includeAll { model.refresh() }
    }
    func applicationShouldTerminateAfterLastWindowClosed(_ sender:NSApplication) -> Bool { true }
    func windowDidResize(_ notification:Notification) { window?.contentView?.needsDisplay = true }
    func key(_ event:NSEvent) -> NSEvent? {
        if NSApp.keyWindow != window || model.preview != nil || model.review != nil || model.management != nil { return event }
        let flags = event.modifierFlags.intersection(.deviceIndependentFlagsMask)
        if flags.contains(.command) || flags.contains(.control) || flags.contains(.option) { return event }
        if let view = window.firstResponder as? NSTextView,view.isEditable { return event }
        switch event.keyCode {
        case 125: model.move(1)
        case 126: model.move(-1)
        case 123: model.arrow(right:false)
        case 124: model.arrow(right:true)
        case 36,76:
            if let e = model.current {
                if e.directory { model.reveal(e,expand:true) } else { model.open(e) }
            }
        case 49:
            if let e = model.current,!e.directory && !e.missing && !e.alias { model.preview = e }
            else if let line = model.lines.first(where: { $0.id == model.selected }) { model.toggle(line) }
        case 53: model.search = ""
        default: return event
        }
        return nil
    }
    @objc private func action(_ item:NSMenuItem) {
        if model.preview != nil || model.review != nil || model.management != nil { return }
        switch item.tag {
        case 1: model.wantSearch = true
        case 2: model.refresh(manual:true,queue:true)
        case 3: if let e = model.current { model.copy(e.path) }
        case 4: if let e = model.current { model.locate(e) }
        case 5: model.inspector.toggle()
        case 6: if let e = model.current { model.favorite(e) }
        case 7: if let e = model.current { model.choose(e) }
        default: break
        }
    }
    private func makeMenu() {
        let bar = NSMenu()
        func submenu(_ title:String) -> NSMenu {
            let item = NSMenuItem()
            bar.addItem(item)
            let menu = NSMenu(title:title); item.submenu = menu
            return menu
        }
        func add(_ menu:NSMenu,_ title:String,_ key:String,_ tag:Int,_ mods:NSEvent.ModifierFlags = .command) {
            let item = menu.addItem(withTitle:title,action:#selector(action(_:)),keyEquivalent:key)
            item.target = self; item.tag = tag; item.keyEquivalentModifierMask = mods
        }
        let app = submenu("会话文件树")
        app.addItem(withTitle:"关于会话文件树",action:#selector(NSApplication.orderFrontStandardAboutPanel(_:)),keyEquivalent:"")
        app.addItem(.separator())
        app.addItem(withTitle:"隐藏会话文件树",action:#selector(NSApplication.hide(_:)),keyEquivalent:"h")
        app.addItem(withTitle:"退出会话文件树",action:#selector(NSApplication.terminate(_:)),keyEquivalent:"q")
        let file = submenu("文件")
        add(file,"在 Finder 中显示","\r",4)
        add(file,"复制完整路径","c",3,[.command,.shift])
        add(file,"添加或取消收藏","d",6)
        add(file,"关联外部文件或文件夹…","o",7)
        file.addItem(.separator())
        file.addItem(withTitle:"关闭窗口",action:#selector(NSWindow.performClose(_:)),keyEquivalent:"w")
        let edit = submenu("编辑")
        for (title,selector,key) in [("撤销","undo:","z"),("剪切","cut:","x"),("复制","copy:","c"),("粘贴","paste:","v"),("全选","selectAll:","a")] {
            edit.addItem(withTitle:title,action:Selector(selector),keyEquivalent:key)
        }
        let view = submenu("显示")
        add(view,"搜索","f",1); add(view,"刷新","r",2); add(view,"显示或隐藏详情","i",5)
        let win = submenu("窗口")
        win.addItem(withTitle:"最小化",action:#selector(NSWindow.performMiniaturize(_:)),keyEquivalent:"m")
        win.addItem(withTitle:"缩放",action:#selector(NSWindow.performZoom(_:)),keyEquivalent:"")
        NSApp.mainMenu = bar
        NSApp.windowsMenu = win
    }
}
