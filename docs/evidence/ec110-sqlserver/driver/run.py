"""Run the EC-110 SQL Server comparison without altering product source or existing databases."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import uuid

BASELINE = "0e724941132326074f2b760ee8a1c145df85990e"
CANDIDATE = "911176faa59a89076a4de006879c40106b17a9a1"


def git(root, *args):
    return subprocess.check_output(["git", *args], cwd=root, text=True).strip()


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--baseline", required=True, type=Path)
    parser.add_argument("--candidate", required=True, type=Path)
    parser.add_argument("--dotnet", required=True, type=Path)
    parser.add_argument("--settings", required=True, type=Path)
    parser.add_argument("--evidence", required=True, type=Path)
    parser.add_argument("--count", default=1000, type=int)
    args = parser.parse_args()
    root = Path(__file__).resolve().parent
    output = args.evidence.resolve()
    output.mkdir(exist_ok=False, parents=True)
    sources = {"baseline": args.baseline.resolve(), "candidate": args.candidate.resolve()}
    expected = {"baseline": BASELINE, "candidate": CANDIDATE}
    for name, path in sources.items():
        if git(path, "rev-parse", "HEAD") != expected[name] or git(path, "status", "--porcelain"):
            raise ValueError("Exact clean product source is required: " + name)
    dotnet = args.dotnet.resolve()
    env = dict(os.environ, DOTNET_ROOT=str(dotnet.parent))
    source_hashes = {name: sha(root / name) for name in ["Program.cs", "ProviderQualification.csproj", "run.py"]}
    workload = sources["candidate"] / "tools/Krackend.Runtime.PersistenceBenchmarks"
    workload_hashes = {name: sha(workload / name) for name in ["RuntimeBenchmarkHarness.cs", "BenchmarkCommandDispatcher.cs", "BenchmarkArtifactFactory.cs"]}
    binaries = {}
    for name, path in sources.items():
        target = output / "builds" / name
        with (output / (name + "-build.log")).open("w") as log:
            subprocess.run([str(dotnet), "build", str(root / "ProviderQualification.csproj"), "-c", "Release", "-o", str(target),
                            "-p:ProductionSourceRoot=" + str(path), "-p:BenchmarkSourceRoot=" + str(sources["candidate"]),
                            "-p:RestoreSources=https://api.nuget.org/v3/index.json", "-m:1", "--disable-build-servers"],
                           cwd=root, env=env, stdout=log, stderr=subprocess.STDOUT, check=True)
        binaries[name] = target / "ProviderQualification.dll"
        (output / (name + "-packages.lock.json")).write_bytes((root / "packages.lock.json").read_bytes())
    env["EC110_SQL_CONNECTION"] = json.loads(args.settings.read_text())["connectionPrefix"]
    run_id = uuid.uuid4().hex[:12]
    records = []
    # ABBA reduces one-way warm-cache/time-order bias; it is not a statistical acceptance test.
    for index, name in enumerate(["baseline", "candidate", "candidate", "baseline"]):
        file = output / (str(index + 1) + "-" + name + ".json")
        database = "NovaEc110_" + run_id + "_" + str(index + 1)
        with (output / (str(index + 1) + "-" + name + ".log")).open("w") as log:
            subprocess.run([str(dotnet), str(binaries[name]), str(file), str(args.count), expected[name], database],
                           cwd=root, env=env, stdout=log, stderr=subprocess.STDOUT, check=True)
        record = json.loads(file.read_text())
        if record["sourceSha"] != expected[name] or record["completed"] != args.count or record["failed"] or record["pending"] or not record["durableAuditPassed"]:
            raise ValueError("A measured run did not pass its durable audit.")
        records.append({"condition": name, "evidence": file.name, "sha256": sha(file), "measurement": record})
        print(name + ": " + str(record["completed"]) + " complete; " + str(record["usefulSagasPerSecond"]) + " sagas/s", flush=True)
    for name, path in sources.items():
        if git(path, "rev-parse", "HEAD") != expected[name] or git(path, "status", "--porcelain"):
            raise ValueError("Product source changed during measurement: " + name)
    if any(sha(root / name) != digest for name, digest in source_hashes.items()):
        raise ValueError("Driver changed during measurement.")
    resources = json.loads(subprocess.check_output(["docker", "--host=unix:///var/run/docker.sock", "inspect", "nova-ec110-sql-qualification",
                       "--format", '{"image":{{json .Image}},"cpus":{{.HostConfig.NanoCpus}},"memoryBytes":{{.HostConfig.Memory}},"mounts":{{json .Mounts}}}'], text=True))
    summary = {"scenario": "EC-110 matched SQL Server comparison", "baseline": BASELINE, "candidate": CANDIDATE,
               "order": [r["condition"] for r in records], "countPerRun": args.count, "driverSourceSha256": source_hashes,
               "sharedWorkloadSha256": workload_hashes, "sqlResources": resources, "runs": records,
               "broker": "recorded transport; external broker qualification still pending",
               "acceptanceThresholds": None, "humanAcceptancePending": True}
    (output / "comparison.json").write_text(json.dumps(summary, indent=2) + "\n")


if __name__ == "__main__":
    main()
