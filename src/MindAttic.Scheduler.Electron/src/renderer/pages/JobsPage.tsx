import { Button, EmptyState } from "@mindattic/electron-react";
import { host } from "../host";

/** A placeholder until the jobs grid (M.SCHD-T285): it shows that the backend is connected. */
export function JobsPage() {
  const jobs = host.useHostState("scheduler.jobs");
  const status = host.useHostState("scheduler.status");
  const refresh = host.useHostCall("scheduler.jobs.refresh");
  const count = jobs ? `${jobs.items.length.toLocaleString()} jobs from ${status?.source ?? "the backend"}` : "Connecting to the backend...";
  return (
    <EmptyState
      title="MindAttic Scheduler"
      description={status?.error ?? count}
      actions={
        <Button disabled={!status || status.refreshing || refresh.loading} onClick={() => void refresh.call({})}>
          Refresh
        </Button>
      }
    />
  );
}
