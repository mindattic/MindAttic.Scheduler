import "@mindattic/electron-react/styles.css";
import "@mindattic/electron-shell/styles.css";
import { defineApp, mountApp } from "@mindattic/electron-shell";
import contract from "../../contract";
import { JobsPage } from "./pages/JobsPage";

const app = defineApp({
  name: "MindAttic Scheduler",
  pages: [{ id: "jobs", title: "Jobs", path: "/", component: JobsPage }],
});

mountApp(app, "#root", { contract, role: "electron" });
