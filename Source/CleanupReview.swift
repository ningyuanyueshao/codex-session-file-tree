import SwiftUI

struct CleanupReview: View {
    @ObservedObject var model: Library
    let plan: CleanupPlan
    @State private var selected: Set<String>
    init(model:Library,plan:CleanupPlan) {
        self.model = model
        self.plan = plan
        _selected = State(initialValue:Set(plan.folders.map(\.path)))
    }
    var body: some View {
        VStack(alignment:.leading,spacing:16) {
            HStack(alignment:.top,spacing:13) {
                Image(systemName:"trash").font(.system(size:23,weight:.medium)).foregroundStyle(.red)
                    .frame(width:45,height:45).background(Color.red.opacity(0.095),in:RoundedRectangle(cornerRadius:12))
                VStack(alignment:.leading,spacing:5) {
                    Text("将所选文件夹移到废纸篓？").font(.system(size:18,weight:.semibold))
                    Text(plan.session.name+" · "+plan.session.day).font(.system(size:13)).foregroundStyle(.secondary)
                        .lineLimit(3).fixedSize(horizontal:false,vertical:true)
                }
            }
            Text("根据本机索引判断，会话已删除。请核对下方路径。整个文件夹都会移动，包括隐藏文件和未展开的内容。")
                .font(.system(size:13)).lineSpacing(3).fixedSize(horizontal:false,vertical:true)
            ScrollView {
                VStack(alignment:.leading,spacing:0) {
                    ForEach(plan.folders) { folder in
                        if folder.id != plan.folders.first?.id { Divider() }
                        HStack(alignment:.top,spacing:10) {
                            Toggle("",isOn:Binding(get:{ selected.contains(folder.path) },set:{ enabled in
                                if enabled { selected.insert(folder.path) } else { selected.remove(folder.path) }
                            })).toggleStyle(.checkbox).labelsHidden().accessibilityLabel(folder.label)
                            VStack(alignment:.leading,spacing:5) {
                                Text(folder.label).font(.system(size:13,weight:.medium))
                                Text(folder.path).font(.system(size:11.5,design:.monospaced)).foregroundStyle(.secondary)
                                    .lineSpacing(2).textSelection(.enabled).fixedSize(horizontal:false,vertical:true)
                            }.frame(maxWidth:.infinity,alignment:.leading)
                            Button { NSWorkspace.shared.activateFileViewerSelecting([folder.url]) } label: {
                                Image(systemName:"folder.badge.magnifyingglass").font(.system(size:15))
                            }.buttonStyle(.plain).help("在 Finder 中核对目录")
                        }.padding(.vertical,12).padding(.horizontal,13)
                    }
                }
            }.frame(height:min(268,CGFloat(plan.folders.count)*90))
                .background(Color.page,in:RoundedRectangle(cornerRadius:8))
                .overlay(RoundedRectangle(cornerRadius:8).stroke(Color.divider,lineWidth:1))
                .disabled(model.moving)
            Label("保留目录以外的关联文件。清空废纸篓前，可在 Finder 中恢复。",systemImage:"info.circle")
                .font(.system(size:12)).foregroundStyle(.secondary).fixedSize(horizontal:false,vertical:true)
            HStack(spacing:10) {
                if model.moving || model.loading { ProgressView().controlSize(.small) }
                Text(model.moving ? "正在移动…" : "已选 \(selected.count) 个文件夹").font(.system(size:12)).foregroundStyle(.secondary)
                Spacer()
                Button("取消") { model.cancelCleanup() }.keyboardShortcut(.cancelAction).disabled(model.moving)
                Button("移到废纸篓",role:.destructive) { model.confirmCleanup(plan,selected:selected) }
                    .buttonStyle(.borderedProminent).tint(Color.red)
                    .disabled(selected.isEmpty || model.moving || model.loading)
            }.controlSize(.large)
        }.padding(24).frame(width:550).background(Color.panel).interactiveDismissDisabled(model.moving)
    }
}
