import { createApp } from "@mindattic/electron-main";

void createApp({
  name: "scheduler",
  title: "MindAttic Scheduler",
  protocol: "mindattic-scheduler",
  bridgeRole: "electron",
  window: { width: 1180, height: 640 },
  backend: {
    appName: "MindAttic.Scheduler",
    devPath: "../MindAttic.Scheduler.UiHost/bin/Debug/net10.0/MindAttic.Scheduler.UiHost.exe",
  },
});
