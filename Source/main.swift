import AppKit
MainActor.assumeIsolated {
    let app = NSApplication.shared
    app.setActivationPolicy(.regular)
    let controller = WindowController(model:Library())
    app.delegate = controller
    withExtendedLifetime(controller) { app.run() }
}
