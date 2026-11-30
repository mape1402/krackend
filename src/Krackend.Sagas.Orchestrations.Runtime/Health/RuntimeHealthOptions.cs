namespace Krackend.Sagas.Orchestrations.Runtime.Health;

/// <summary>Configures the lightweight runtime health snapshot collector.</summary>
public sealed class RuntimeHealthOptions
{
    /// <summary>Enables periodic health collection.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the collection interval.</summary>
    public int CollectionIntervalSeconds { get; set; } = 10;

    /// <summary>Gets or sets the maximum time allowed for one contributor.</summary>
    public int ContributorTimeoutSeconds { get; set; } = 3;

    /// <summary>Gets or sets how long storage contributors wait after foreground work becomes quiet.</summary>
    public int ForegroundQuietPeriodMilliseconds { get; set; } = 1_000;

    /// <summary>Gets or sets the target complete orchestration duration.</summary>
    public int CompletionSlaSeconds { get; set; } = 10;

    /// <summary>Gets or sets the rolling performance window.</summary>
    public int EvaluationWindowMinutes { get; set; } = 5;

    /// <summary>Gets or sets when active work first requires attention.</summary>
    public int AttentionAfterSeconds { get; set; } = 15;

    /// <summary>Gets or sets when recoverable work is considered stalled.</summary>
    public int StalledAfterSeconds { get; set; } = 30;

    /// <summary>Gets or sets when stalled work becomes critical.</summary>
    public int CriticalAfterSeconds { get; set; } = 60;

    /// <summary>Gets or sets the largest bounded sample read from a hot store.</summary>
    public int MaximumSampleSize { get; set; } = 1_000;

    /// <summary>Gets or sets how many recent health incidents remain in memory.</summary>
    public int MaximumIncidents { get; set; } = 100;

    /// <summary>Gets or sets how many collection points remain available to dashboard charts.</summary>
    public int MaximumActivitySamples { get; set; } = 180;

    /// <summary>Gets or sets how many days compacted health and traffic history is retained.</summary>
    public int HistoryRetentionDays { get; set; } = 30;

    /// <summary>Gets or sets whether warnings and errors are projected for the health dashboard.</summary>
    public bool CaptureLogIncidents { get; set; } = true;

    /// <summary>Gets or sets the bounded, non-blocking warning and error capture capacity.</summary>
    public int LogIncidentBufferCapacity { get; set; } = 4_096;

    /// <summary>Gets or sets how frequently captured incidents are compacted outside the hot path.</summary>
    public int LogIncidentFlushIntervalSeconds { get; set; } = 10;

    /// <summary>Gets or sets the maximum retained message or template length after sanitization.</summary>
    public int LogIncidentMaximumMessageLength { get; set; } = 2_000;

    /// <summary>Gets or sets how many days compacted warning and error incidents are retained.</summary>
    public int LogIncidentRetentionDays { get; set; } = 30;

    /// <summary>Gets or sets whether a host-provided end-to-end functional pulse runs periodically.</summary>
    public bool FunctionalPulseEnabled { get; set; }

    /// <summary>Gets or sets the interval between functional pulse executions.</summary>
    public int FunctionalPulseIntervalSeconds { get; set; } = 60;

    /// <summary>Gets or sets the maximum duration of one functional pulse.</summary>
    public int FunctionalPulseTimeoutSeconds { get; set; } = 15;
}
