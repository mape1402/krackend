# EC-110 SQL Server qualification

This measurement driver compares the immediate pre-feature base `0e724941132326074f2b760ee8a1c145df85990e`
and integrated candidate `911176faa59a89076a4de006879c40106b17a9a1`. It reuses the exact integrated
benchmark workload for both product revisions, enables the same SQL Server physical optimizations,
and explicitly selects durable routine/success history and relational transport on the legacy base.
Those switches are absent on the candidate, whose canonical contract is unconditional.

The direct engine callback used by this workload does not generate ingress callback-receipt
IDs (the recorded count is zero in both conditions). It does not replace receipt-specific
regressions or qualify a real Pigeon/broker ingress path.

The scenario is one messaging task, recorded dispatch, actual runtime callback, and an independent
SQL-context read of the committed completion. It additionally audits all persisted instances, tasks,
attempts, acknowledged dispatches and transition rows, including ten warmup sagas per fresh database.
SQL Server must use normal durability. Runs use one worker and ABBA order; cold latency is recorded
separately. No historical performance threshold, statistical significance, external broker,
shared QA/UAT host, crash/power-loss test or human acceptance is inferred.

Use clean source checkouts, .NET10 and a dedicated SQL Server2022 container named
`nova-ec110-sql-qualification` on `127.0.0.1:14339`, with no shared volumes. Record both
requested Docker limits and effective cgroup limits. This Cloud's rootless daemon reports
that container cgroups are unavailable: its requested2CPU/3GiB settings are not enforced;
the effective shared Cloud quota is4CPUs/16GiB. The SQL container is configured with a
2048MiB engine memory budget. These resource observations apply equally to both conditions.
Create a private JSON settings file with `connectionPrefix` set to its SQL connection string;
the prefix need not include a database. Keep credentials outside source control. The program
rejects other endpoints and existing databases; it never resets an existing store.

```sh
python run.py --baseline /path/to/base --candidate /path/to/candidate \
  --dotnet /path/to/dotnet --settings /private/settings.json \
  --evidence /fresh/external/evidence --count 1000
```

Both binaries are built before any measurement. The output retains raw samples, binary and input
hashes, dependency locks, per-run durable audits, SQL version/resources and a comparison manifest.
This is qualification evidence for the existing complete feature PR76; it introduces no product
source change and opens no additional feature PR. Standalone QA-to-UAT lifecycle and acceptance
remain INFRA-20 and Mario's identified-candidate UAT decision.

After the four measurements, `verify_restart.py --evidence <directory> --terminate-owned-sql`
hashes every ordered row of six canonical tables in each database, terminates only the
label-checked owned SQL container with SIGKILL, starts it and requires identical row counts
and SHA256 values. The receipt distinguishes unclean process recovery from physical power loss.
It also retains observed cgroups and daemon warnings so requested limits are not mistaken
for enforced limits.
