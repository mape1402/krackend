"""Verify unchanged canonical SQL rows after an unclean stop of this task's owned container."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import subprocess
import time

CONTAINER = "nova-ec110-sql-qualification"
TABLES = ["OrchestrationInstances", "StageExecutions", "TaskExecutions", "TaskExecutionAttempts", "TaskDispatches", "ExecutionTransitions"]


def docker(*args, **options):
    return subprocess.check_output(["docker", "--host=unix:///var/run/docker.sock", *args], text=True, **options)


def sql(query):
    shell = 'export SQLCMDPASSWORD="$MSSQL_SA_PASSWORD"\nexec /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -l 5 -m 1 -h -1 -W -s "|"'
    return docker("exec", "-i", CONTAINER, "sh", "-c", shell, input=query, stderr=subprocess.PIPE)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--evidence", required=True, type=Path)
    parser.add_argument("--terminate-owned-sql", required=True, action="store_true")
    args = parser.parse_args()
    root = args.evidence.resolve()
    result = root / "crash-recovery.json"
    before_file, after_file = root / "canonical-before-restart.json", root / "canonical-after-restart.json"
    if any(p.exists() for p in [result, before_file, after_file]):
        raise ValueError("Existing recovery evidence cannot be overwritten.")
    comparison = json.loads((root / "comparison.json").read_text())
    if len(comparison["runs"]) != 4 or any(not r["measurement"]["durableAuditPassed"] for r in comparison["runs"]):
        raise ValueError("Complete successful measurements are required before terminating SQL.")
    info = json.loads(docker("inspect", CONTAINER))[0]
    if info["Config"]["Labels"].get("codex.task") != "ec110-provider-qualification" or info["Mounts"]:
        raise ValueError("Only this task's dedicated container without shared volumes may be terminated.")
    databases = [r["measurement"]["database"] for r in comparison["runs"]]
    if len(set(databases)) != 4 or any(not re.fullmatch(r"NovaEc110_[A-Za-z0-9_]+", name) for name in databases):
        raise ValueError("Unexpected database inventory.")
    query = "SET NOCOUNT ON;\n"
    for name in databases:
        query += f"USE [{name}];\n"
        for table in TABLES:
            query += (f"SELECT '{name}','{table}',COUNT_BIG(*),CONVERT(VARCHAR(64),HASHBYTES('SHA2_256',"
                      f"(SELECT * FROM [Runtime].[{table}] ORDER BY [Id] FOR JSON PATH,INCLUDE_NULL_VALUES)),2)"
                      f" FROM [Runtime].[{table}];\n")

    def snapshot():
        rows = []
        for line in sql(query).splitlines():
            values = [v.strip() for v in line.split("|")]
            if len(values) != 4 or not re.fullmatch(r"[0-9A-F]{64}", values[3]):
                raise ValueError("Unexpected canonical snapshot output.")
            rows.append({"database": values[0], "table": values[1], "rows": int(values[2]), "sha256": values[3].lower()})
        if len(rows) != 24:
            raise ValueError("Incomplete canonical snapshot.")
        return rows

    before = snapshot()
    before_file.write_text(json.dumps(before, indent=2) + "\n")
    # No product/shared resources are touched: the exact owned container ID/label was checked above.
    subprocess.run(["docker", "--host=unix:///var/run/docker.sock", "kill", "--signal", "KILL", CONTAINER], check=True, stdout=subprocess.DEVNULL)
    stopped = json.loads(docker("inspect", CONTAINER))[0]
    if stopped["Id"] != info["Id"] or stopped["State"]["ExitCode"] != 137:
        raise ValueError("Expected unclean termination was not observed.")
    subprocess.run(["docker", "--host=unix:///var/run/docker.sock", "start", CONTAINER], check=True, stdout=subprocess.DEVNULL)
    deadline = time.monotonic() + 120
    while True:
        try:
            after = snapshot()
            break
        except subprocess.CalledProcessError:
            if time.monotonic() >= deadline:
                raise
            time.sleep(1)
    after_file.write_text(json.dumps(after, indent=2) + "\n")
    if before != after:
        raise ValueError("Canonical data changed across SQL recovery.")
    observed = docker("exec", CONTAINER, "sh", "-c", "cat /sys/fs/cgroup/memory.max; cat /sys/fs/cgroup/cpu.max").splitlines()
    resources = {"requestedNanoCpus": info["HostConfig"]["NanoCpus"], "requestedMemoryBytes": info["HostConfig"]["Memory"],
                 "observedMemoryMax": observed[0], "observedCpuMax": observed[1],
                 "daemonWarnings": json.loads(docker("info", "--format", "{{json .Warnings}}"))}
    receipt = {"passed": True, "scope": "Unclean SQL container/process termination and recovery; not power-loss or shared QA/UAT qualification.",
               "containerId": info["Id"], "imageId": info["Image"], "sourceComparisonSha256": hashlib.sha256((root / "comparison.json").read_bytes()).hexdigest(),
               "terminationExitCode": 137, "databases": databases, "tablesVerified": len(before), "rowIdentitiesStatusesPayloadsAndMetadataUnchanged": True,
               "beforeSha256": hashlib.sha256(before_file.read_bytes()).hexdigest(), "afterSha256": hashlib.sha256(after_file.read_bytes()).hexdigest(),
               "resources": resources, "humanAcceptancePending": True}
    result.write_text(json.dumps(receipt, indent=2) + "\n")
    print(json.dumps({"passed": True, "databases": 4, "tablesVerified": 24, "evidence": str(result)}))


if __name__ == "__main__":
    main()
