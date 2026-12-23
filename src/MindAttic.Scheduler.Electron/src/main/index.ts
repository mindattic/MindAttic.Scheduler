import { createApp } from "@mindattic/electron-main";

void createApp({
  name: "scheduler",
  title: "MindAttic Scheduler",
  protocol: "mindattic-scheduler",
  bridgeRole: "electron",
  window: { width: 1180, height: 640 },
  backend: {
    // The UiHost's discovery file is %LOCALAPPDATA%\MindAttic\Scheduler\uihost.json, beside the Scheduler's other files.
    appName: "Scheduler",
    exeName: "MindAttic.Scheduler.UiHost.exe",
    devPath: "../MindAttic.Scheduler.UiHost/bin/Debug/net10.0/MindAttic.Scheduler.UiHost.exe",
  },
});
