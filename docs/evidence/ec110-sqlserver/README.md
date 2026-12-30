# EC-110 SQL Server measurement and recovery evidence

Complete feature source is integrated in [Krackend PR76](https://github.com/mape1402/krackend/pull/76). This branch retains qualification evidence and a reusable driver; it proposes no product change or additional feature PR.

| Metric | Before EC-110 | Integrated EC-110 |
|---|---:|---:|
| Source | `0e724941132326074f2b760ee8a1c145df85990e` | `911176faa59a89076a4de006879c40106b17a9a1` |
| Accepted/completed |2000/2000|2000/2000|
| Failed/pending |0/0|0/0|
| Useful sagas/s |14.232195|12.228867|
| Pooled p50 ms |60.7488|73.4103|
| Pooled p95 ms |143.8458|153.7181|
| Pooled p99 ms |204.6141|209.7571|
| Max ms |500.8266|452.7616|

Observed candidate throughput change: **-14.076%**; pooled p95 change **+6.863%**. This is an open performance qualification input, not a no-regression or UAT verdict. Historical thresholds remain unavailable; Mario judges the identified UAT candidate.

The same fixed one-stage workload and driver source run both product revisions with normal-durability SQL Server2022, SQL-provider optimizations enabled, one worker, ABBA order and fresh databases. Legacy success/routine-history switches are explicitly durable and embedding disabled; those switches are removed in the candidate. There are ten additional warmups per database. Independent SQL reads audit1010 completed instances/tasks/attempts/acknowledged dispatches and7070 transitions per run.

After measurement, an unclean SIGKILL of only the label-checked owned SQL container was followed by recovery. Ordered full-row SHA256 values and counts of all six canonical tables in all four databases match exactly before/after: **24/24 tables PASS**. This tests SQL process recovery, not physical power loss.

The rootless daemon does not enforce requested container cgroups. Actual shared Cloud limits are **4CPUs/16GiB**; requested2CPUs/3GiB are recorded separately. SQL is configured with a2048MiB engine memory budget. See raw resource output and recovery receipt for observations.

Scope: actual SQL persistence and direct runtime callbacks with recorded transport. This workload generates no ingress callback-receipt IDs; receipt-specific source regressions remain separate. No external broker, shared standalone QA/UAT host, deployment, immutable package-feed candidate or performance/human acceptance is claimed. INFRA-20 remains the lifecycle/handoff dependency.

[Raw comparison](raw/comparison.json), [recovery receipt](raw/crash-recovery.json), [summary](summary.json), dependency locks and all samples/build logs are retained under raw/. [Driver](driver/README.md) is copied to a separate directory outside the product source checkouts before execution. Its production inputs must remain clean at the exact recorded SHAs. Credentials are supplied privately and are excluded from this branch.
