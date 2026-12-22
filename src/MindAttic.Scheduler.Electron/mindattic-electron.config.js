/** Options for `mindattic-electron` (build, dev, release); everything left out is the kit's default. */
export default {
  appName: "MindAttic.Scheduler",
  main: { bundle: [/^@mindattic\//] },
  builder: {
    appId: "com.mindattic.scheduler",
    icon: "../../assets/icon.ico",
    config: { productName: "MindAttic Scheduler", executableName: "MindAttic.Scheduler.Electron" },
  },
};
