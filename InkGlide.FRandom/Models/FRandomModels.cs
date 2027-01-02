namespace InkGlide.FRandom.Models;

/// <summary>
/// 课堂学生档案记录。
/// </summary>
public sealed class StudentRecord
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Gender { get; set; } = string.Empty;
    public string Group { get; set; } = string.Empty;
    public double Weight { get; set; } = 1.0;
    public bool IsActive { get; set; } = true;
    public string? AvatarPath { get; set; }
    public string? CustomAnnouncement { get; set; }
    public string? CustomAudioPath { get; set; }

    public StudentRecord Clone() => new()
    {
        Id = Id,
        Name = Name,
        Gender = Gender,
        Group = Group,
        Weight = Weight,
        IsActive = IsActive,
        AvatarPath = AvatarPath,
        CustomAnnouncement = CustomAnnouncement,
        CustomAudioPath = CustomAudioPath
    };
}

/// <summary>
/// 班级或学科专属名册。
/// </summary>
public sealed class ClassRoster
{
    public string RosterId { get; set; } = "default";
    public string Name { get; set; } = "默认班级";
    public List<string> BoundSubjects { get; set; } = [];
    public List<StudentRecord> Students { get; set; } = [];
    public List<string> DrawnStudentKeys { get; set; } = [];
    public Dictionary<string, int> PickCountMap { get; set; } = new(StringComparer.Ordinal);
    public List<string> RecentPickedQueue { get; set; } = [];
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public static string GetStudentKey(StudentRecord student) =>
        string.IsNullOrWhiteSpace(student.Id) ? student.Name.Trim() : $"{student.Id.Trim()}::{student.Name.Trim()}";
}

/// <summary>
/// 课堂抽奖奖品项（支持权重、总库存与剩余库存、图片和专属文案）。
/// </summary>
public sealed class LotteryPrize
{
    public string PrizeId { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = string.Empty;
    public string TierLabel { get; set; } = "普通奖";
    public double Weight { get; set; } = 1.0;
    public int TotalStock { get; set; } = 1;
    public int RemainingStock { get; set; } = 1;
    public string? ImagePath { get; set; }
    public string? CustomAnnouncement { get; set; }
}

/// <summary>
/// 课堂抽奖奖池。
/// </summary>
public sealed class LotteryPool
{
    public string PoolId { get; set; } = "default";
    public string Name { get; set; } = "课堂激励奖池";
    public List<LotteryPrize> Prizes { get; set; } = [];
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public enum FRandomDrawMode
{
    RollCall = 0,
    QuickDraw = 1,
    Lottery = 2,
    RandomNumber = 3
}

/// <summary>
/// 单个抽中结果条目（供悬浮卡片、全屏滚动动画、历史表与语音模板渲染共用）。
/// </summary>
public sealed record DrawPickedItem(
    string DisplayName,
    string? StudentId = null,
    string? Group = null,
    string? Gender = null,
    string? Subtitle = null,
    string? AvatarPath = null,
    string? CustomAnnouncement = null,
    string? CustomAudioPath = null);

/// <summary>
/// 外部随机信标或公证服务见证信息（支持 League of Entropy drand 公开信标与自定义公证端点）。
/// </summary>
public sealed record VerifiableWitnessRecord(
    string WitnessKind,
    string ProviderLabel,
    string? EndpointUrl,
    long? BeaconRound,
    string? BeaconRandomnessHex,
    string? BeaconSignatureHex,
    string? ClientNonceHex,
    DateTimeOffset CommittedAtUtc,
    string? PreDrawCommitmentSha256 = null,
    DateTimeOffset? BeaconPublishAtUtc = null);

/// <summary>
/// 证明独立验算的分步核对条目。
/// </summary>
public sealed record ProofVerificationStep(
    string Title,
    bool Passed,
    string Detail);

/// <summary>
/// ChaCha20 单轮重演轨迹（供透明展示每轮无偏随机数与落点索引）。
/// </summary>
public sealed record ProofDrawTraceStep(
    int RoundIndex,
    int RemainingPoolSize,
    uint RawRandomUInt32,
    int SelectedCandidateIndex,
    string CandidateLabel);

/// <summary>
/// 证明独立验算完整报告。
/// </summary>
public sealed record ProofVerificationReport(
    bool IsValid,
    string Summary,
    IReadOnlyList<string> ReplayedWinners,
    IReadOnlyList<ProofVerificationStep> Steps,
    IReadOnlyList<ProofDrawTraceStep>? DrawTrace = null);

/// <summary>
/// RFC 7539 ChaCha20 可验证公平抽选证明包。
/// 严格诚信红线：凡编排干预的抽选严禁生成或伪造本对象。
/// </summary>
public sealed record VerifiableProofRecord(
    string Protocol,
    string SeedHex,
    string NonceHex,
    string CandidateFingerprintSha256,
    IReadOnlyList<string> OrderedCandidateLabels,
    int RequestedCount,
    IReadOnlyList<int> SelectedIndices,
    string ResultDigestSha256,
    DateTimeOffset GeneratedAtUtc,
    VerifiableWitnessRecord? Witness = null);

/// <summary>
/// 可跨设备导出与导入独立验算的证明信封文件格式（.igproof.json）。
/// </summary>
public sealed record VerifiableProofPackage(
    string Format,
    string SourceName,
    string? SubjectName,
    string AlgorithmLabel,
    DateTimeOffset ExportedAtUtc,
    IReadOnlyList<string> PickedNames,
    VerifiableProofRecord Proof);

/// <summary>
/// 单次抽选历史记录。
/// </summary>
public sealed class DrawHistoryEntry
{
    public string BatchId { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public DateTimeOffset TimestampUtc { get; set; } = DateTimeOffset.UtcNow;
    public FRandomDrawMode Mode { get; set; }
    public string SourceName { get; set; } = string.Empty;
    public string AlgorithmLabel { get; set; } = string.Empty;
    public string? SubjectName { get; set; }
    public bool IsOrchestrated { get; set; }
    public List<DrawPickedItem> Items { get; set; } = [];
    public VerifiableProofRecord? VerifiableProof { get; set; }
}

/// <summary>
/// 自定义趣味播报文案库。
/// </summary>
public sealed class AnnouncementTextLibrary
{
    public string LibraryId { get; set; } = "default";
    public string Name { get; set; } = "默认课堂播报文案";
    public bool UseSequentialOrder { get; set; }
    public int NextSequentialIndex { get; set; }
    public List<string> RollCallTemplates { get; set; } =
    [
        "有请 {name} 同学回答问题！",
        "幸运降临，请 {name} 同学上台展示！",
        "让我们听听 {name} 同学的精彩想法！",
        "下一位发言代表：{name}！"
    ];
    public List<string> LotteryTemplates { get; set; } =
    [
        "恭喜抽中 {prize}！",
        "欧气满满，获得 {prize}！"
    ];
}

/// <summary>
/// 受四重门控保护的本地课堂编排规则方案（支持隐藏倍率、必中、固定队列、排斥豁免、本轮延后与按学科自动切换）。
/// </summary>
public sealed class OrchestrationProfile
{
    public string ProfileId { get; set; } = "default";
    public string Name { get; set; } = "公开课默认编排方案";
    public string? BoundSubjectName { get; set; }
    public string? BoundRosterId { get; set; }

    // 五类独立规则开关（必中与固定队列在交互层面互斥，保留各自名单数据）
    public bool EnableHiddenWeights { get; set; } = true;
    public bool EnableExcluded { get; set; } = true;
    public bool EnableDeferred { get; set; } = true;
    public bool EnableGuaranteed { get; set; }
    public bool EnableOrderedQueue { get; set; } = true;

    /// <summary>隐藏概率倍率（键为学生姓名，值范围为 0..100；1 为正常，0 表示沉底排在末尾）。</summary>
    public Dictionary<string, double> HiddenMultipliers { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>排斥豁免名单：全局不参与抽选，主名册仍保持正常在册显示。</summary>
    public List<string> ExcludedTargetNames { get; set; } = [];

    /// <summary>本轮延后名单：当前轮次暂不抽中，进入新一轮后可自动恢复。</summary>
    public List<string> DeferredTargetNames { get; set; } = [];

    /// <summary>本轮必中名单：本轮优先排在最前（多人时按隐藏倍率加权采样）。</summary>
    public List<string> GuaranteedTargetNames { get; set; } = [];

    /// <summary>固定出场队列：按列表顺序依次出场。</summary>
    public List<string> OrderedTargetNames { get; set; } = [];

    public int CursorIndex { get; set; }
    public bool LoopSequence { get; set; }
    public bool AutoClearDeferOnRoundReset { get; set; } = true;

    /// <summary>是否限制本方案仅生效指定次数（耗尽后自动回退正常公平抽取）。</summary>
    public bool LimitDrawCount { get; set; }

    /// <summary>开启次数限制时的剩余生效次数。</summary>
    public int RemainingActiveDraws { get; set; } = 3;

    public bool IsDrawBudgetExhausted => LimitDrawCount && RemainingActiveDraws <= 0;

    public void SetOrderedQueueEnabled(bool enabled)
    {
        EnableOrderedQueue = enabled;
        if (enabled) EnableGuaranteed = false;
    }

    public void SetGuaranteedEnabled(bool enabled)
    {
        EnableGuaranteed = enabled;
        if (enabled) EnableOrderedQueue = false;
    }

    public bool HasAnyActiveRule()
    {
        if (EnableHiddenWeights && HiddenMultipliers.Values.Any(v => Math.Abs(v - 1.0) > 0.0001))
        {
            return true;
        }

        if (EnableExcluded && ExcludedTargetNames.Count > 0) return true;
        if (EnableDeferred && DeferredTargetNames.Count > 0) return true;
        if (EnableGuaranteed && GuaranteedTargetNames.Count > 0) return true;
        if (EnableOrderedQueue && OrderedTargetNames.Count > 0) return true;
        return false;
    }
}
