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
    DateTimeOffset GeneratedAtUtc);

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
/// 受四重门控保护的本地课堂编排规则方案（支持按 ClassFabric 学科自动切换）。
/// </summary>
public sealed class OrchestrationProfile
{
    public string ProfileId { get; set; } = "default";
    public string Name { get; set; } = "公开课默认编排方案";
    public string? BoundSubjectName { get; set; }
    public string? BoundRosterId { get; set; }
    public List<string> OrderedTargetNames { get; set; } = [];
    public int CursorIndex { get; set; }
    public bool LoopSequence { get; set; }
}
