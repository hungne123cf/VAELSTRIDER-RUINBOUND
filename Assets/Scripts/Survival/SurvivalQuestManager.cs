using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Dữ liệu lưu trữ Nhiệm Vụ Sinh Tồn (nhúng trực tiếp trong survival_world_save.json).
/// Tương thích ngược 100%: save cũ không có trường này sẽ khởi tạo mặc định từ Hành Trình bước 1.
/// </summary>
[Serializable]
public class SurvivalQuestSaveData
{
    public bool initialized = false;
    public int journeyIndex = 0;            // 0..11, >= 12 là hoàn tất toàn bộ Hành Trình
    public int journeyProgress = 0;
    public bool journeyClaimPending = false;

    public int dailyDay = 0;
    public List<string> dailyIds = new List<string>();
    public List<int> dailyTargets = new List<int>();
    public List<int> dailyProgress = new List<int>();
    public List<bool> dailyClaimed = new List<bool>();
    public bool dailyBonusClaimed = false;

    // 500 Nhiệm Vụ Hệ Thống (25 chuỗi x 20 bậc — lưu cực gọn chỉ 50 số nguyên, tương thích ngược 100%)
    public int[] systemTrackCounts = new int[SurvivalQuestDatabase.SYSTEM_TRACK_COUNT];
    public int[] systemTrackClaimedMask = new int[SurvivalQuestDatabase.SYSTEM_TRACK_COUNT];

    // Hợp Đồng Vô Hạn (3 slot song song, nhận xong tự sinh hợp đồng mới mãi mãi)
    public int endlessCompleted = 0;
    public int endlessNextNumber = 4;
    public int[] endlessSlotNumbers = new int[] { 1, 2, 3 };
    public int[] endlessSlotProgress = new int[] { 0, 0, 0 };
}

/// <summary>
/// VAELSTRIDER: RUINBOUND - Bộ Quản Lý Nhiệm Vụ Chế Độ Sinh Tồn (SurvivalQuestManager)
/// - 100% hướng sự kiện (0 Update() polling, 0 GC alloc mỗi frame).
/// - Cô lập tuyệt đối với chế độ Story (mọi handler kiểm tra SurvivalWorldSaveManager.IsSurvivalScene()).
/// - Hành Trình 12 bước tuần tự + 3 Nhiệm Vụ Hằng Ngày reset vào mỗi Bình Minh (theo ngày trong game).
/// - Tiến độ được GIỮ NGUYÊN khi tử trận (chỉ cấp độ reset về 1).
/// - Nhiệm vụ hằng ngày đã xong nhưng chưa nhận sẽ tự động cộng thưởng trước khi reset sang ngày mới.
/// </summary>
public class SurvivalQuestManager : MonoBehaviour
{
    public static SurvivalQuestManager Instance { get; private set; }

    public event Action OnQuestStateChanged;

    private int journeyIndex = 0;
    private int journeyProgress = 0;
    private bool journeyClaimPending = false;

    private int dailyDay = 0;
    private readonly List<string> dailyIds = new List<string>(3);
    private readonly List<int> dailyTargets = new List<int>(3);
    private readonly List<int> dailyProgress = new List<int>(3);
    private readonly List<bool> dailyClaimed = new List<bool>(3);
    private bool dailyBonusClaimed = false;

    // 500 Nhiệm Vụ Hệ Thống (O(1) per event, 0 GC)
    private readonly int[] systemTrackCounts = new int[SurvivalQuestDatabase.SYSTEM_TRACK_COUNT];
    private readonly int[] systemTrackClaimedMask = new int[SurvivalQuestDatabase.SYSTEM_TRACK_COUNT];

    // Hợp Đồng Vô Hạn (3 slot song song — không bao giờ hết nhiệm vụ)
    public const int ENDLESS_SLOT_COUNT = 3;
    private int endlessCompleted = 0;
    private int endlessNextNumber = 4;
    private readonly int[] endlessSlotNumbers = new int[] { 1, 2, 3 };
    private readonly int[] endlessSlotProgress = new int[] { 0, 0, 0 };
    private readonly SurvivalQuestDef[] endlessSlotDefs = new SurvivalQuestDef[ENDLESS_SLOT_COUNT];

    // Trạng thái xem trong Sổ Tay Sinh Tồn (Tab 4: Hành Trình / Hệ Thống 500 / Vô Hạn)
    private enum QuestBookView { JourneyDaily = 0, System500 = 1, Endless = 2 }
    private QuestBookView bookView = QuestBookView.JourneyDaily;
    private int systemDiffFilter = -1; // -1 = Tất Cả, 0..3 = Medium/Hard/Extreme/Demon
    private int systemPageIndex = 0;
    private const int SYSTEM_CARDS_PER_PAGE = 6; // 3 thẻ trái + 3 thẻ phải

    private bool hasImportedState = false;
    private Transform cachedPlayer;

    public int EndlessCompleted => endlessCompleted;

    public int JourneyIndex => journeyIndex;
    public int JourneyProgress => journeyProgress;
    public bool JourneyClaimPending => journeyClaimPending;
    public bool IsJourneyComplete => journeyIndex >= SurvivalQuestDatabase.Journey.Length;
    public int DailyDay => dailyDay;
    public bool DailyBonusClaimed => dailyBonusClaimed;

    public static SurvivalQuestManager EnsureInstance()
    {
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<SurvivalQuestManager>();
        if (existing != null)
        {
            Instance = existing;
            return Instance;
        }

        GameObject go = new GameObject("SurvivalQuestManager");
        Instance = go.AddComponent<SurvivalQuestManager>();
        return Instance;
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    void Start()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return;

        // Đảm bảo luôn có 3 nhiệm vụ hằng ngày nếu chưa load từ save (save mới)
        if (!hasImportedState)
        {
            int curDay = GetCurrentGameDay();
            RollDailyForDay(curDay, autoGrantUnclaimed: false, showPopup: false);
            EnsureEndlessSlotsReady();
            NotifyChanged();
        }

        SurvivalQuestTrackerHUD.EnsureInstance();
    }

    void OnEnable()
    {
        SurvivalQuestEvents.OnEvent += HandleQuestEvent;
        SurvivalCreatureAI.OnCreatureDied += HandleCreatureDied;
        SurvivalDayNightCycle.OnNewDay += HandleNewDay;
        LocalizationManager.OnLanguageChanged += HandleLanguageChanged;
    }

    void OnDisable()
    {
        SurvivalQuestEvents.OnEvent -= HandleQuestEvent;
        SurvivalCreatureAI.OnCreatureDied -= HandleCreatureDied;
        SurvivalDayNightCycle.OnNewDay -= HandleNewDay;
        LocalizationManager.OnLanguageChanged -= HandleLanguageChanged;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private int GetCurrentGameDay()
    {
        return SurvivalDayNightCycle.Instance != null ? Mathf.Max(1, SurvivalDayNightCycle.Instance.DayNumber) : 1;
    }

    // ─── XỬ LÝ SỰ KIỆN ──────────────────────────────────────────────────────

    private void HandleLanguageChanged()
    {
        NotifyChanged();
    }

    private void HandleCreatureDied(SurvivalCreatureAI dead)
    {
        if (dead == null || !SurvivalWorldSaveManager.IsSurvivalScene()) return;
        SurvivalQuestEventType evt = dead.Species == SurvivalCreatureAI.CreatureSpecies.Goru
            ? SurvivalQuestEventType.KilledGoru
            : SurvivalQuestEventType.KilledGobu;
        HandleQuestEvent(evt, 1, -1);
    }

    private void HandleNewDay(int newDayNumber)
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return;
        if (newDayNumber <= dailyDay) return;

        RollDailyForDay(newDayNumber, autoGrantUnclaimed: true, showPopup: true);
        NotifyChanged();
        SurvivalWorldSaveManager.Instance?.SaveWorldState();
    }

    private void HandleQuestEvent(SurvivalQuestEventType type, int amount, int param)
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene() || amount <= 0) return;

        bool changed = false;

        // 1. Kiểm tra bước Hành Trình đang hoạt động
        if (!IsJourneyComplete && !journeyClaimPending)
        {
            var jDef = SurvivalQuestDatabase.Journey[journeyIndex];
            if (jDef.Matches(type, param))
            {
                int target = jDef.minTarget;
                int next = Mathf.Min(target, journeyProgress + amount);
                if (next != journeyProgress)
                {
                    journeyProgress = next;
                    changed = true;
                    if (journeyProgress >= target)
                    {
                        journeyClaimPending = true;
                        AnnounceCompleted(jDef, target);
                    }
                }
            }
        }

        // 2. Kiểm tra 3 Nhiệm Vụ Hằng Ngày
        for (int i = 0; i < dailyIds.Count; i++)
        {
            if (i >= dailyTargets.Count || i >= dailyProgress.Count || i >= dailyClaimed.Count) break;
            if (dailyClaimed[i]) continue;
            int target = dailyTargets[i];
            if (dailyProgress[i] >= target) continue;

            var dDef = SurvivalQuestDatabase.FindDaily(dailyIds[i]);
            if (dDef != null && dDef.Matches(type, param))
            {
                int next = Mathf.Min(target, dailyProgress[i] + amount);
                if (next != dailyProgress[i])
                {
                    dailyProgress[i] = next;
                    changed = true;
                    if (dailyProgress[i] >= target)
                    {
                        AnnounceCompleted(dDef, target);
                    }
                }
            }
        }

        // 3. Kiểm tra 500 Nhiệm Vụ Hệ Thống (O(1) quét đúng 25 chuỗi thành tích — 0 GC!)
        var tracks = SurvivalQuestDatabase.SystemTracks;
        var sysQuests = SurvivalQuestDatabase.SystemQuests;
        for (int t = 0; t < tracks.Length; t++)
        {
            var tr = tracks[t];
            if (tr.evt != type || (tr.param >= 0 && tr.param != param)) continue;

            int prev = systemTrackCounts[t];
            int next = prev + amount;
            systemTrackCounts[t] = next;
            changed = true;

            // Kiểm tra xem có vừa vượt qua mốc nào chưa nhận trong 20 bậc của chuỗi này không
            int mask = systemTrackClaimedMask[t];
            int baseIdx = t * SurvivalQuestDatabase.SYSTEM_TIERS_PER_TRACK;
            for (int tier = 0; tier < SurvivalQuestDatabase.SYSTEM_TIERS_PER_TRACK; tier++)
            {
                if ((mask & (1 << tier)) != 0) continue;
                int target = tr.targets[tier];
                if (prev < target && next >= target)
                {
                    AnnounceCompleted(sysQuests[baseIdx + tier], target);
                    break;
                }
            }
        }

        // 4. Kiểm tra 3 Hợp Đồng Vô Hạn
        EnsureEndlessSlotsReady();
        for (int s = 0; s < ENDLESS_SLOT_COUNT; s++)
        {
            var eDef = endlessSlotDefs[s];
            if (eDef == null) continue;
            int target = eDef.minTarget;
            if (endlessSlotProgress[s] >= target) continue;
            if (!eDef.Matches(type, param)) continue;

            int next = Mathf.Min(target, endlessSlotProgress[s] + amount);
            if (next != endlessSlotProgress[s])
            {
                endlessSlotProgress[s] = next;
                changed = true;
                if (endlessSlotProgress[s] >= target)
                {
                    AnnounceCompleted(eDef, target);
                }
            }
        }

        if (changed)
        {
            NotifyChanged();
            SurvivalWorldSaveManager.Instance?.SaveWorldState();
        }
    }

    // ─── NHẬN THƯỞNG (CLAIM) ────────────────────────────────────────────────

    public bool HasAnyClaimable()
    {
        if (journeyClaimPending && !IsJourneyComplete) return true;
        for (int i = 0; i < dailyIds.Count; i++)
        {
            if (IsDailyReadyToClaim(i)) return true;
        }
        if (IsDailyBonusReadyToClaim()) return true;
        if (CountSystemClaimable() > 0) return true;
        if (CountEndlessClaimable() > 0) return true;
        return false;
    }

    public bool IsSystemQuestClaimed(int trackIdx, int tierIdx)
    {
        if (trackIdx < 0 || trackIdx >= systemTrackClaimedMask.Length || tierIdx < 0 || tierIdx >= SurvivalQuestDatabase.SYSTEM_TIERS_PER_TRACK) return false;
        return (systemTrackClaimedMask[trackIdx] & (1 << tierIdx)) != 0;
    }

    public bool IsSystemQuestReady(int trackIdx, int tierIdx)
    {
        if (IsSystemQuestClaimed(trackIdx, tierIdx)) return false;
        var tracks = SurvivalQuestDatabase.SystemTracks;
        if (trackIdx < 0 || trackIdx >= tracks.Length) return false;
        return systemTrackCounts[trackIdx] >= tracks[trackIdx].targets[tierIdx];
    }

    public int CountSystemClaimable()
    {
        int count = 0;
        var tracks = SurvivalQuestDatabase.SystemTracks;
        for (int t = 0; t < tracks.Length; t++)
        {
            int cur = systemTrackCounts[t];
            int mask = systemTrackClaimedMask[t];
            var targets = tracks[t].targets;
            for (int tier = 0; tier < targets.Length; tier++)
            {
                if ((mask & (1 << tier)) == 0 && cur >= targets[tier]) count++;
            }
        }
        return count;
    }

    public int CountSystemCompleted()
    {
        int count = 0;
        for (int t = 0; t < systemTrackClaimedMask.Length; t++)
        {
            int mask = systemTrackClaimedMask[t];
            for (int tier = 0; tier < SurvivalQuestDatabase.SYSTEM_TIERS_PER_TRACK; tier++)
            {
                if ((mask & (1 << tier)) != 0) count++;
            }
        }
        return count;
    }

    public bool ClaimSystemQuest(int trackIdx, int tierIdx)
    {
        if (!IsSystemQuestReady(trackIdx, tierIdx)) return false;
        int idx = trackIdx * SurvivalQuestDatabase.SYSTEM_TIERS_PER_TRACK + tierIdx;
        var def = SurvivalQuestDatabase.SystemQuests[idx];
        systemTrackClaimedMask[trackIdx] |= (1 << tierIdx);

        GrantReward(def.rewardExp, def.hasRewardItem ? (SurvivalItemType?)def.rewardItem : null, def.rewardAmount);
        if (SoundManager.Instance != null) SoundManager.Instance.PlayUpgradeSuccess();
        NotifyChanged();
        SurvivalWorldSaveManager.Instance?.SaveWorldState();
        return true;
    }

    private void EnsureEndlessSlotsReady()
    {
        for (int s = 0; s < ENDLESS_SLOT_COUNT; s++)
        {
            if (endlessSlotNumbers[s] <= 0)
            {
                endlessSlotNumbers[s] = endlessNextNumber++;
                endlessSlotProgress[s] = 0;
            }
            if (endlessSlotDefs[s] == null || endlessSlotDefs[s].id != $"endless_{endlessSlotNumbers[s]}")
            {
                endlessSlotDefs[s] = SurvivalQuestDatabase.GenerateEndlessContract(endlessSlotNumbers[s]);
            }
        }
    }

    public int CountEndlessClaimable()
    {
        EnsureEndlessSlotsReady();
        int c = 0;
        for (int s = 0; s < ENDLESS_SLOT_COUNT; s++)
        {
            if (endlessSlotDefs[s] != null && endlessSlotProgress[s] >= endlessSlotDefs[s].minTarget) c++;
        }
        return c;
    }

    public bool ClaimEndlessContract(int slotIdx)
    {
        if (slotIdx < 0 || slotIdx >= ENDLESS_SLOT_COUNT) return false;
        EnsureEndlessSlotsReady();
        var def = endlessSlotDefs[slotIdx];
        if (def == null || endlessSlotProgress[slotIdx] < def.minTarget) return false;

        GrantReward(def.rewardExp, def.hasRewardItem ? (SurvivalItemType?)def.rewardItem : null, def.rewardAmount);
        endlessCompleted++;

        // Sinh ngay Hợp Đồng Vô Hạn kế tiếp với độ khó & phần thưởng tăng dần mãi mãi!
        endlessSlotNumbers[slotIdx] = endlessNextNumber++;
        endlessSlotProgress[slotIdx] = 0;
        endlessSlotDefs[slotIdx] = SurvivalQuestDatabase.GenerateEndlessContract(endlessSlotNumbers[slotIdx]);

        if (SoundManager.Instance != null) SoundManager.Instance.PlayUpgradeSuccess();
        NotifyChanged();
        SurvivalWorldSaveManager.Instance?.SaveWorldState();
        return true;
    }

    public bool IsDailyReadyToClaim(int index)
    {
        if (index < 0 || index >= dailyIds.Count) return false;
        if (index >= dailyTargets.Count || index >= dailyProgress.Count || index >= dailyClaimed.Count) return false;
        return !dailyClaimed[index] && dailyProgress[index] >= dailyTargets[index];
    }

    public bool IsDailyBonusReadyToClaim()
    {
        if (dailyBonusClaimed || dailyIds.Count < SurvivalQuestDatabase.DAILY_COUNT) return false;
        for (int i = 0; i < dailyIds.Count; i++)
        {
            if (i >= dailyProgress.Count || i >= dailyTargets.Count) return false;
            if (dailyProgress[i] < dailyTargets[i]) return false;
        }
        return true;
    }

    public bool ClaimJourney()
    {
        if (IsJourneyComplete || !journeyClaimPending) return false;

        var def = SurvivalQuestDatabase.Journey[journeyIndex];
        GrantReward(def.rewardExp, def.hasRewardItem ? (SurvivalItemType?)def.rewardItem : null, def.rewardAmount);

        journeyClaimPending = false;
        journeyProgress = 0;
        journeyIndex++;

        if (SoundManager.Instance != null) SoundManager.Instance.PlayUpgradeSuccess();
        NotifyChanged();
        SurvivalWorldSaveManager.Instance?.SaveWorldState();
        return true;
    }

    public bool ClaimDaily(int index)
    {
        if (!IsDailyReadyToClaim(index)) return false;

        var def = SurvivalQuestDatabase.FindDaily(dailyIds[index]);
        dailyClaimed[index] = true;
        if (def != null)
        {
            GrantReward(def.rewardExp, def.hasRewardItem ? (SurvivalItemType?)def.rewardItem : null, def.rewardAmount);
        }

        if (SoundManager.Instance != null) SoundManager.Instance.PlayUpgradeSuccess();
        NotifyChanged();
        SurvivalWorldSaveManager.Instance?.SaveWorldState();
        return true;
    }

    public bool ClaimDailyBonus()
    {
        if (!IsDailyBonusReadyToClaim()) return false;

        dailyBonusClaimed = true;
        GrantReward(
            SurvivalQuestDatabase.DAILY_BONUS_EXP,
            SurvivalQuestDatabase.DAILY_BONUS_ITEM,
            SurvivalQuestDatabase.DAILY_BONUS_AMOUNT);

        if (SoundManager.Instance != null) SoundManager.Instance.PlayUpgradeSuccess();
        NotifyChanged();
        SurvivalWorldSaveManager.Instance?.SaveWorldState();
        return true;
    }

    private void GrantReward(int exp, SurvivalItemType? item, int amount)
    {
        if (exp > 0 && PlayerLevelSystem.Instance != null)
        {
            PlayerLevelSystem.Instance.AddExp(exp);
        }
        if (item.HasValue && amount > 0 && SurvivalInventorySystem.Instance != null)
        {
            SurvivalInventorySystem.Instance.AddItemSilent(item.Value, amount);
        }

        string msg = exp > 0 ? $"+{exp} EXP" : "";
        if (item.HasValue && amount > 0)
        {
            string itStr = $"+{amount} {SurvivalInventorySystem.GetItemNameVN(item.Value)}";
            msg = string.IsNullOrEmpty(msg) ? itStr : msg + "  " + itStr;
        }
        if (!string.IsNullOrEmpty(msg))
        {
            ShowWorldPopup(msg, new Color(1f, 0.88f, 0.35f));
        }
    }

    private void RollDailyForDay(int dayNumber, bool autoGrantUnclaimed, bool showPopup)
    {
        if (autoGrantUnclaimed)
        {
            // Tự động cộng thưởng các nhiệm vụ hằng ngày đã xong nhưng chưa bấm Nhận trước khi reset
            for (int i = 0; i < dailyIds.Count; i++)
            {
                if (IsDailyReadyToClaim(i))
                {
                    var def = SurvivalQuestDatabase.FindDaily(dailyIds[i]);
                    dailyClaimed[i] = true;
                    if (def != null)
                    {
                        GrantReward(def.rewardExp, def.hasRewardItem ? (SurvivalItemType?)def.rewardItem : null, def.rewardAmount);
                    }
                }
            }
            if (IsDailyBonusReadyToClaim())
            {
                dailyBonusClaimed = true;
                GrantReward(
                    SurvivalQuestDatabase.DAILY_BONUS_EXP,
                    SurvivalQuestDatabase.DAILY_BONUS_ITEM,
                    SurvivalQuestDatabase.DAILY_BONUS_AMOUNT);
            }
        }

        dailyDay = Mathf.Max(1, dayNumber);
        SurvivalQuestDatabase.RollDaily(dailyDay, dailyIds, dailyTargets);
        dailyProgress.Clear();
        dailyClaimed.Clear();
        for (int i = 0; i < dailyIds.Count; i++)
        {
            dailyProgress.Add(0);
            dailyClaimed.Add(false);
        }
        dailyBonusClaimed = false;

        if (showPopup)
        {
            SurvivalQuestTrackerHUD.EnsureInstance()?.ShowNewDailyQuests(dailyDay);
        }
    }

    // ─── THÔNG TIN HIỂN THỊ CHO TRACKER HUD ─────────────────────────────────

    public void GetTrackerDisplay(out string header, out string body, out float progress01, out bool claimReady)
    {
        claimReady = HasAnyClaimable();

        // Ưu tiên 1: Bước Hành Trình hiện tại
        if (!IsJourneyComplete)
        {
            var def = SurvivalQuestDatabase.Journey[journeyIndex];
            int target = def.minTarget;
            header = LocalizationManager.T(
                $"HÀNH TRÌNH {journeyIndex + 1}/{SurvivalQuestDatabase.Journey.Length}",
                $"JOURNEY {journeyIndex + 1}/{SurvivalQuestDatabase.Journey.Length}");

            if (journeyClaimPending)
            {
                body = LocalizationManager.T("Hoàn thành! Chạm để nhận thưởng", "Complete! Tap to claim");
                progress01 = 1f;
            }
            else
            {
                body = $"{def.GetTitle(target)}  ({journeyProgress}/{target})";
                progress01 = target > 0 ? (float)journeyProgress / target : 0f;
            }
            return;
        }

        // Ưu tiên 2: Nhiệm vụ Hằng Ngày có thưởng chờ nhận hoặc chưa xong đầu tiên
        header = LocalizationManager.T($"HẰNG NGÀY - NGÀY {dailyDay}", $"DAILY - DAY {dailyDay}");
        for (int i = 0; i < dailyIds.Count; i++)
        {
            if (IsDailyReadyToClaim(i))
            {
                body = LocalizationManager.T("Có thưởng Hằng Ngày! Chạm để nhận", "Daily reward ready! Tap to claim");
                progress01 = 1f;
                return;
            }
        }
        if (IsDailyBonusReadyToClaim())
        {
            body = LocalizationManager.T("Xong cả 3! Chạm nhận thưởng lớn", "All 3 done! Tap for bonus");
            progress01 = 1f;
            return;
        }
        for (int i = 0; i < dailyIds.Count; i++)
        {
            if (i < dailyClaimed.Count && !dailyClaimed[i])
            {
                var def = SurvivalQuestDatabase.FindDaily(dailyIds[i]);
                if (def != null)
                {
                    int target = dailyTargets[i];
                    int cur = dailyProgress[i];
                    body = $"{def.GetTitle(target)}  ({cur}/{target})";
                    progress01 = target > 0 ? (float)cur / target : 0f;
                    return;
                }
            }
        }

        body = LocalizationManager.T("Đã xong hết hôm nay!", "All done for today!");
        progress01 = 1f;
    }

    // ─── DỰNG TRANG NHIỆM VỤ TRONG SỔ TAY SINH TỒN (SPREAD #4) ──────────────

    public void BuildBookPages(Transform leftParent, Transform rightParent, TextMeshProUGUI leftHeader, TextMeshProUGUI rightHeader)
    {
        EnsureEndlessSlotsReady();

        // Thanh 3 nút chuyển mục ở đầu trang trái: HÀNH TRÌNH | HỆ THỐNG (500) | VÔ HẠN
        float topOffset = BuildBookSubTabs(leftParent);

        if (bookView == QuestBookView.JourneyDaily)
        {
            if (leftHeader != null)
            {
                leftHeader.text = LocalizationManager.T(
                    $"HÀNH TRÌNH ({Mathf.Min(journeyIndex, SurvivalQuestDatabase.Journey.Length)}/{SurvivalQuestDatabase.Journey.Length})",
                    $"JOURNEY ({Mathf.Min(journeyIndex, SurvivalQuestDatabase.Journey.Length)}/{SurvivalQuestDatabase.Journey.Length})");
            }
            if (rightHeader != null)
            {
                rightHeader.text = LocalizationManager.T(
                    $"HẰNG NGÀY - NGÀY {dailyDay}",
                    $"DAILY QUESTS - DAY {dailyDay}");
            }
            BuildJourneyLeftPage(leftParent, topOffset);
            BuildDailyRightPage(rightParent);
        }
        else if (bookView == QuestBookView.System500)
        {
            int done500 = CountSystemCompleted();
            int ready500 = CountSystemClaimable();
            if (leftHeader != null)
            {
                leftHeader.text = LocalizationManager.T(
                    $"HỆ THỐNG ({done500}/{SurvivalQuestDatabase.SYSTEM_QUEST_TOTAL})",
                    $"SYSTEM ({done500}/{SurvivalQuestDatabase.SYSTEM_QUEST_TOTAL})");
            }
            if (rightHeader != null)
            {
                rightHeader.text = ready500 > 0
                    ? LocalizationManager.T($"CHỜ NHẬN: {ready500}", $"READY TO CLAIM: {ready500}")
                    : LocalizationManager.T("THÀNH TÍCH SINH TỒN", "SURVIVAL MILESTONES");
            }
            BuildSystem500Pages(leftParent, rightParent, topOffset);
        }
        else // QuestBookView.Endless
        {
            if (leftHeader != null)
            {
                leftHeader.text = LocalizationManager.T(
                    $"HỢP ĐỒNG VÔ HẠN (ĐÃ XONG: {endlessCompleted})",
                    $"ENDLESS CONTRACTS (DONE: {endlessCompleted})");
            }
            if (rightHeader != null)
            {
                rightHeader.text = LocalizationManager.T("BẢNG ĐỘ KHÓ & PHẦN THƯỞNG", "DIFFICULTY & REWARDS");
            }
            BuildEndlessPages(leftParent, rightParent, topOffset);
        }
    }

    private float BuildBookSubTabs(Transform leftParent)
    {
        if (leftParent == null) return 0f;

        int readySys = CountSystemClaimable();
        int readyEnd = CountEndlessClaimable();
        string sysLbl = readySys > 0
            ? LocalizationManager.T($"HỆ THỐNG ({readySys})", $"SYSTEM ({readySys})")
            : LocalizationManager.T("HỆ THỐNG 500", "SYSTEM 500");
        string endLbl = readyEnd > 0
            ? LocalizationManager.T($"VÔ HẠN ({readyEnd})", $"ENDLESS ({readyEnd})")
            : LocalizationManager.T("VÔ HẠN", "ENDLESS");

        BuildSubTabBtn(leftParent, "SubTab_Journey",
            LocalizationManager.T("HÀNH TRÌNH", "JOURNEY"),
            0f, 206f, bookView == QuestBookView.JourneyDaily, () =>
            {
                bookView = QuestBookView.JourneyDaily;
                RefreshBookIfOpen();
            });

        BuildSubTabBtn(leftParent, "SubTab_System500", sysLbl,
            214f, 214f, bookView == QuestBookView.System500, () =>
            {
                bookView = QuestBookView.System500;
                RefreshBookIfOpen();
            });

        BuildSubTabBtn(leftParent, "SubTab_Endless", endLbl,
            436f, 206f, bookView == QuestBookView.Endless, () =>
            {
                bookView = QuestBookView.Endless;
                RefreshBookIfOpen();
            });

        return -52f;
    }

    private void BuildSubTabBtn(Transform parent, string name, string label, float x, float w, bool active, Action onClick)
    {
        Color bg = active ? SurvivalQuestUI.QuestBlue : new Color(0.76f, 0.68f, 0.54f, 1f);
        var btn = SurvivalQuestUI.Button(parent, name, label,
            new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(x, 0f), new Vector2(w, 42f), bg, true, () =>
            {
                if (SoundManager.Instance != null) SoundManager.Instance.PlayButtonClick();
                onClick?.Invoke();
            });
        var txt = btn.GetComponentInChildren<TextMeshProUGUI>();
        if (txt != null)
        {
            txt.fontSize = 17f;
            txt.enableAutoSizing = true;
            txt.fontSizeMin = 13f;
            txt.fontSizeMax = 17f;
            txt.color = active ? Color.white : SurvivalQuestUI.PaperDark;
        }
    }

    private void BuildSystem500Pages(Transform leftParent, Transform rightParent, float leftStartY)
    {
        if (leftParent == null || rightParent == null) return;

        // Hàng 5 nút lọc độ khó ở đầu trang trái (ngay dưới SubTab)
        float filterY = leftStartY;
        string[] fLabels = new string[]
        {
            LocalizationManager.T("TẤT CẢ", "ALL"),
            LocalizationManager.T("T.BÌNH", "MED"),
            LocalizationManager.T("KHÓ", "HARD"),
            LocalizationManager.T("C.KHÓ", "EXT."),
            LocalizationManager.T("ÁC QUỶ", "DEMON")
        };
        float fw = 122f;
        for (int i = 0; i < 5; i++)
        {
            int filterVal = i - 1; // -1, 0, 1, 2, 3
            bool sel = systemDiffFilter == filterVal;
            Color bg = sel
                ? (filterVal < 0 ? SurvivalQuestUI.PaperDark : SurvivalQuestDatabase.GetDifficultyColor((SurvivalQuestDifficulty)filterVal))
                : new Color(0.84f, 0.77f, 0.64f, 1f);
            var fBtn = SurvivalQuestUI.Button(leftParent, "Filter_" + i, fLabels[i],
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(i * (fw + 7f), filterY), new Vector2(fw, 36f), bg, true, () =>
                {
                    if (SoundManager.Instance != null) SoundManager.Instance.PlayButtonClick();
                    systemDiffFilter = filterVal;
                    systemPageIndex = 0;
                    RefreshBookIfOpen();
                });
            var fTxt = fBtn.GetComponentInChildren<TextMeshProUGUI>();
            if (fTxt != null)
            {
                fTxt.fontSize = 15f;
                fTxt.enableAutoSizing = true;
                fTxt.fontSizeMin = 11f;
                fTxt.fontSizeMax = 15f;
                fTxt.color = sel ? Color.white : SurvivalQuestUI.PaperDark;
            }
        }

        // Lọc & sắp xếp: 1) Chờ Nhận (Ready) lên đầu -> 2) Đang Làm -> 3) Đã Nhận xuống cuối
        var all = SurvivalQuestDatabase.SystemQuests;
        var filtered = new List<SurvivalQuestDef>(all.Length);
        for (int i = 0; i < all.Length; i++)
        {
            if (systemDiffFilter >= 0 && (int)all[i].difficulty != systemDiffFilter) continue;
            filtered.Add(all[i]);
        }

        filtered.Sort((a, b) =>
        {
            int pa = GetSystemSortBucket(a);
            int pb = GetSystemSortBucket(b);
            if (pa != pb) return pa.CompareTo(pb);
            if (a.tierIndex != b.tierIndex) return a.tierIndex.CompareTo(b.tierIndex);
            return a.trackIndex.CompareTo(b.trackIndex);
        });

        int totalPages = Mathf.Max(1, (filtered.Count + SYSTEM_CARDS_PER_PAGE - 1) / SYSTEM_CARDS_PER_PAGE);
        systemPageIndex = Mathf.Clamp(systemPageIndex, 0, totalPages - 1);

        int startIdx = systemPageIndex * SYSTEM_CARDS_PER_PAGE;
        int endIdx = Mathf.Min(filtered.Count, startIdx + SYSTEM_CARDS_PER_PAGE);

        // 3 thẻ trang trái (bắt đầu từ filterY - 46)
        float yL = filterY - 46f;
        // 3 thẻ trang phải (bắt đầu từ 0)
        float yR = 0f;
        const float cardH = 156f;
        const float gap = 10f;

        for (int i = startIdx; i < endIdx; i++)
        {
            int local = i - startIdx;
            bool isLeft = local < 3;
            Transform targetParent = isLeft ? leftParent : rightParent;
            float y = isLeft ? yL : yR;

            BuildSystemQuestCard(targetParent, filtered[i], y, cardH);

            if (isLeft) yL -= (cardH + gap);
            else yR -= (cardH + gap);
        }

        // Thanh chuyển trang ở đáy trang phải (< TRƯỚC | TRANG X/Y | SAU >)
        float navY = -514f;
        SurvivalQuestUI.Button(rightParent, "Btn_SysPrev",
            LocalizationManager.T("< TRƯỚC", "< PREV"),
            new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(10f, navY), new Vector2(166f, 46f),
            systemPageIndex > 0 ? SurvivalQuestUI.QuestBlue : SurvivalQuestUI.DisabledBtn,
            systemPageIndex > 0, () =>
            {
                if (SoundManager.Instance != null) SoundManager.Instance.PlayButtonClick();
                systemPageIndex = Mathf.Max(0, systemPageIndex - 1);
                RefreshBookIfOpen();
            });

        var pgTxt = SurvivalQuestUI.Text(rightParent, "SysPageNum",
            LocalizationManager.T($"TRANG {systemPageIndex + 1}/{totalPages} ({filtered.Count} NV)",
                                  $"PAGE {systemPageIndex + 1}/{totalPages} ({filtered.Count})"),
            19, SurvivalQuestUI.PaperDark, new Vector2(182f, navY - 4f), new Vector2(280f, 38f), TextAlignmentOptions.Center);
        pgTxt.fontStyle = FontStyles.Bold;
        pgTxt.enableAutoSizing = true; pgTxt.fontSizeMin = 14f; pgTxt.fontSizeMax = 19f;

        SurvivalQuestUI.Button(rightParent, "Btn_SysNext",
            LocalizationManager.T("SAU >", "NEXT >"),
            new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(-10f, navY), new Vector2(166f, 46f),
            systemPageIndex < totalPages - 1 ? SurvivalQuestUI.QuestBlue : SurvivalQuestUI.DisabledBtn,
            systemPageIndex < totalPages - 1, () =>
            {
                if (SoundManager.Instance != null) SoundManager.Instance.PlayButtonClick();
                systemPageIndex = Mathf.Min(totalPages - 1, systemPageIndex + 1);
                RefreshBookIfOpen();
            });
    }

    private int GetSystemSortBucket(SurvivalQuestDef q)
    {
        if (IsSystemQuestReady(q.trackIndex, q.tierIndex)) return 0;   // Chờ Nhận lên đầu!
        if (!IsSystemQuestClaimed(q.trackIndex, q.tierIndex)) return 1; // Đang làm
        return 2;                                                       // Đã nhận xuống cuối
    }

    private void BuildSystemQuestCard(Transform parent, SurvivalQuestDef def, float y, float cardH)
    {
        int trackIdx = def.trackIndex;
        int tierIdx = def.tierIndex;
        int target = def.minTarget;
        int cur = Mathf.Min(target, trackIdx >= 0 && trackIdx < systemTrackCounts.Length ? systemTrackCounts[trackIdx] : 0);
        bool claimed = IsSystemQuestClaimed(trackIdx, tierIdx);
        bool ready = !claimed && cur >= target;
        float pct = target > 0 ? (float)cur / target : 0f;
        Color diffCol = SurvivalQuestDatabase.GetDifficultyColor(def.difficulty);

        Color cardBg = claimed
            ? new Color(0.86f, 0.82f, 0.72f, 0.82f)
            : (ready ? new Color(0.96f, 0.91f, 0.74f, 1f) : SurvivalQuestUI.PaperCard);

        GameObject card = SurvivalQuestUI.Panel(parent, "SysCard_" + def.id,
            new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0f, y), new Vector2(0f, cardH), cardBg);
        SurvivalQuestUI.AddOutline(card, ready ? new Color(0.88f, 0.62f, 0.12f, 1f) : diffCol, ready ? 2.5f : 2f);

        // Nhãn độ khó + bậc (vd: ÁC QUỶ - BẬC 16/20)
        string badgeStr = $"{SurvivalQuestDatabase.GetDifficultyLabel(def.difficulty)}  -  {LocalizationManager.T("BẬC", "TIER")} {tierIdx + 1}/20";
        var badge = SurvivalQuestUI.Text(card.transform, "DiffBadge", badgeStr, 15, diffCol,
            new Vector2(14f, -6f), new Vector2(440f, 24f), TextAlignmentOptions.MidlineLeft);
        badge.fontStyle = FontStyles.Bold;

        string titleStr = claimed
            ? def.GetTitle(target) + " - " + LocalizationManager.T("XONG", "DONE")
            : def.GetTitle(target);
        var title = SurvivalQuestUI.Text(card.transform, "Title", titleStr, 20,
            claimed ? SurvivalQuestUI.PaperFaded : SurvivalQuestUI.PaperDark,
            new Vector2(14f, -30f), new Vector2(616f, 36f), TextAlignmentOptions.MidlineLeft);
        title.fontStyle = FontStyles.Bold;
        title.enableAutoSizing = true; title.fontSizeMin = 15f; title.fontSizeMax = 20f;

        SurvivalQuestUI.ProgressBar(card.transform, "Bar",
            new Vector2(14f, -72f), new Vector2(320f, 20f), pct,
            claimed ? SurvivalQuestUI.PaperFaded : (ready ? SurvivalQuestUI.ClaimGreen : diffCol));

        var pTxt = SurvivalQuestUI.Text(card.transform, "Prog", $"{cur:N0}/{target:N0}", 18, SurvivalQuestUI.PaperDark,
            new Vector2(344f, -68f), new Vector2(130f, 28f), TextAlignmentOptions.MidlineLeft);
        pTxt.fontStyle = FontStyles.Bold;
        pTxt.enableAutoSizing = true; pTxt.fontSizeMin = 13f; pTxt.fontSizeMax = 18f;

        var rewTxt = SurvivalQuestUI.Text(card.transform, "Reward",
            LocalizationManager.T("Thưởng: ", "Reward: ") + def.GetRewardText(),
            17, SurvivalQuestUI.PaperInk, new Vector2(14f, -106f), new Vector2(442f, 36f), TextAlignmentOptions.MidlineLeft);
        rewTxt.fontStyle = FontStyles.Bold;
        rewTxt.enableAutoSizing = true; rewTxt.fontSizeMin = 13f; rewTxt.fontSizeMax = 17f;

        string btnLbl = claimed
            ? LocalizationManager.T("ĐÃ NHẬN", "CLAIMED")
            : (ready ? LocalizationManager.T("NHẬN", "CLAIM") : LocalizationManager.T("ĐANG LÀM", "ACTIVE"));

        SurvivalQuestUI.Button(card.transform, "Btn_ClaimSys", btnLbl,
            new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
            new Vector2(-12f, 12f), new Vector2(150f, 46f),
            ready ? SurvivalQuestUI.ClaimGreen : SurvivalQuestUI.DisabledBtn,
            ready, () =>
            {
                if (ClaimSystemQuest(trackIdx, tierIdx)) RefreshBookIfOpen();
            });
    }

    private void BuildEndlessPages(Transform leftParent, Transform rightParent, float leftStartY)
    {
        if (leftParent == null || rightParent == null) return;

        float y = leftStartY - 6f;
        const float cardH = 166f;
        const float gap = 12f;

        for (int s = 0; s < ENDLESS_SLOT_COUNT; s++)
        {
            int capturedSlot = s;
            var def = endlessSlotDefs[s];
            if (def == null) continue;

            int num = endlessSlotNumbers[s];
            int target = def.minTarget;
            int cur = Mathf.Min(target, endlessSlotProgress[s]);
            bool ready = cur >= target;
            float pct = target > 0 ? (float)cur / target : 0f;
            Color diffCol = SurvivalQuestDatabase.GetDifficultyColor(def.difficulty);

            GameObject card = SurvivalQuestUI.Panel(leftParent, "EndlessCard_" + s,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, y), new Vector2(0f, cardH),
                ready ? new Color(0.96f, 0.91f, 0.74f, 1f) : SurvivalQuestUI.PaperCard);
            SurvivalQuestUI.AddOutline(card, ready ? new Color(0.88f, 0.62f, 0.12f, 1f) : diffCol, 2.5f);

            string tagStr = LocalizationManager.T(
                $"VÔ HẠN #{num}  -  {SurvivalQuestDatabase.GetDifficultyLabel(def.difficulty)}",
                $"ENDLESS #{num}  -  {SurvivalQuestDatabase.GetDifficultyLabel(def.difficulty)}");
            var tag = SurvivalQuestUI.Text(card.transform, "Tag", tagStr, 16, diffCol,
                new Vector2(16f, -8f), new Vector2(460f, 26f), TextAlignmentOptions.MidlineLeft);
            tag.fontStyle = FontStyles.Bold;

            var title = SurvivalQuestUI.Text(card.transform, "Title", def.GetTitle(target), 21, SurvivalQuestUI.PaperDark,
                new Vector2(16f, -36f), new Vector2(612f, 38f), TextAlignmentOptions.MidlineLeft);
            title.fontStyle = FontStyles.Bold;
            title.enableAutoSizing = true; title.fontSizeMin = 16f; title.fontSizeMax = 21f;

            SurvivalQuestUI.ProgressBar(card.transform, "Bar",
                new Vector2(16f, -80f), new Vector2(320f, 20f), pct,
                ready ? SurvivalQuestUI.ClaimGreen : diffCol);

            var pTxt = SurvivalQuestUI.Text(card.transform, "Prog", $"{cur:N0}/{target:N0}", 19, SurvivalQuestUI.PaperDark,
                new Vector2(346f, -76f), new Vector2(126f, 28f), TextAlignmentOptions.MidlineLeft);
            pTxt.fontStyle = FontStyles.Bold;

            var rewTxt = SurvivalQuestUI.Text(card.transform, "Reward",
                LocalizationManager.T("Thưởng: ", "Reward: ") + def.GetRewardText(),
                18, SurvivalQuestUI.PaperInk, new Vector2(16f, -114f), new Vector2(436f, 36f), TextAlignmentOptions.MidlineLeft);
            rewTxt.fontStyle = FontStyles.Bold;
            rewTxt.enableAutoSizing = true; rewTxt.fontSizeMin = 14f; rewTxt.fontSizeMax = 18f;

            SurvivalQuestUI.Button(card.transform, "Btn_ClaimEndless_" + s,
                ready ? LocalizationManager.T("NHẬN & ĐỔI MỚI", "CLAIM & NEXT") : LocalizationManager.T("ĐANG LÀM", "ACTIVE"),
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-12f, 14f), new Vector2(162f, 48f),
                ready ? SurvivalQuestUI.ClaimGreen : SurvivalQuestUI.DisabledBtn,
                ready, () =>
                {
                    if (ClaimEndlessContract(capturedSlot)) RefreshBookIfOpen();
                });

            y -= (cardH + gap);
        }

        // Trang phải: Giải thích cơ chế Vô Hạn & 4 bậc độ khó
        GameObject infoBox = SurvivalQuestUI.Panel(rightParent, "EndlessInfoCard",
            new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0f, 0f), new Vector2(0f, 520f), new Color(0.94f, 0.89f, 0.77f, 1f));
        SurvivalQuestUI.AddOutline(infoBox, SurvivalQuestUI.PaperDark, 2f);

        string infoBody = LocalizationManager.T(
            $"ĐÃ HOÀN THÀNH: {endlessCompleted} HỢP ĐỒNG VÔ HẠN\n" +
            $"THÀNH TÍCH HỆ THỐNG: {CountSystemCompleted()}/{SurvivalQuestDatabase.SYSTEM_QUEST_TOTAL}\n\n" +
            "CƠ CHẾ NHIỆM VỤ VÔ HẠN:\n" +
            "- Hoàn thành 1 hợp đồng sẽ TỰ SINH hợp đồng mới ngay lập tức, không bao giờ hết nhiệm vụ!\n" +
            "- Độ khó xoay vòng 4 cấp & tăng dần mãi mãi:\n\n" +
            "1. TRUNG BÌNH: Dễ hoàn thành, thưởng EXP + nguyên liệu.\n" +
            "2. KHÓ: Mục tiêu cao hơn, thưởng gấp 2.2x EXP + đồ quý.\n" +
            "3. CỰC KHÓ: Thử thách lớn, thưởng gấp 4.8x EXP + Tinh Thể Xanh.\n" +
            "4. ÁC QUỶ: Siêu thử thách, thưởng gấp 10x EXP + rất nhiều Tinh Thể Xanh!",
            $"COMPLETED: {endlessCompleted} ENDLESS CONTRACTS\n" +
            $"SYSTEM MILESTONES: {CountSystemCompleted()}/{SurvivalQuestDatabase.SYSTEM_QUEST_TOTAL}\n\n" +
            "ENDLESS QUEST MECHANIC:\n" +
            "- Claiming a contract IMMEDIATELY spawns a new scaled contract forever!\n" +
            "- Difficulty rotates across 4 tiers with infinite scaling:\n\n" +
            "1. MEDIUM: Balanced goals, EXP + resources.\n" +
            "2. HARD: Higher targets, 2.2x EXP + rare food.\n" +
            "3. EXTREME: Tough challenge, 4.8x EXP + Star Crystals.\n" +
            "4. DEMON: Brutal challenge, 10x EXP + massive Star Crystals!");

        var infoTxt = SurvivalQuestUI.Text(infoBox.transform, "InfoText", infoBody, 20, SurvivalQuestUI.PaperDark,
            Vector2.zero, Vector2.zero, TextAlignmentOptions.TopLeft);
        SurvivalQuestUI.Stretch(infoTxt.rectTransform, new Vector2(22f, 18f), new Vector2(-22f, -18f));
        infoTxt.textWrappingMode = TextWrappingModes.Normal;
        infoTxt.enableAutoSizing = true; infoTxt.fontSizeMin = 15f; infoTxt.fontSizeMax = 20f;
    }

    private void BuildJourneyLeftPage(Transform parent, float startY = 0f)
    {
        if (parent == null) return;

        float y = startY;

        // 1. Thẻ nổi bật cho bước Hành Trình đang hoạt động (hoặc thẻ chúc mừng hoàn tất)
        if (!IsJourneyComplete)
        {
            var cur = SurvivalQuestDatabase.Journey[journeyIndex];
            int target = cur.minTarget;
            float pct = target > 0 ? (float)journeyProgress / target : 0f;

            GameObject card = SurvivalQuestUI.Panel(parent, "CurrentJourneyCard",
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, y), new Vector2(0f, 166f), new Color(0.95f, 0.89f, 0.74f, 1f));
            SurvivalQuestUI.AddOutline(card, journeyClaimPending ? new Color(0.85f, 0.62f, 0.14f, 1f) : new Color(0.46f, 0.34f, 0.20f, 0.9f), 2.5f);

            var stepLbl = SurvivalQuestUI.Text(card.transform, "StepTag",
                LocalizationManager.T($"BƯỚC {journeyIndex + 1}/{SurvivalQuestDatabase.Journey.Length}", $"STEP {journeyIndex + 1}/{SurvivalQuestDatabase.Journey.Length}"),
                18, SurvivalQuestUI.QuestBlue, new Vector2(16f, -8f), new Vector2(360f, 30f), TextAlignmentOptions.MidlineLeft);
            stepLbl.fontStyle = FontStyles.Bold;

            var title = SurvivalQuestUI.Text(card.transform, "Title",
                cur.GetTitle(target), 22, SurvivalQuestUI.PaperDark,
                new Vector2(16f, -38f), new Vector2(612f, 38f), TextAlignmentOptions.MidlineLeft);
            title.fontStyle = FontStyles.Bold;
            title.enableAutoSizing = true; title.fontSizeMin = 17f; title.fontSizeMax = 22f;

            SurvivalQuestUI.ProgressBar(card.transform, "ProgBar",
                new Vector2(16f, -84f), new Vector2(336f, 22f), pct,
                journeyClaimPending ? SurvivalQuestUI.ClaimGreen : SurvivalQuestUI.QuestBlue);

            var progTxt = SurvivalQuestUI.Text(card.transform, "ProgVal",
                $"{journeyProgress}/{target}", 20, SurvivalQuestUI.PaperDark,
                new Vector2(362f, -79f), new Vector2(104f, 32f), TextAlignmentOptions.MidlineLeft);
            progTxt.fontStyle = FontStyles.Bold;

            var rew = SurvivalQuestUI.Text(card.transform, "Reward",
                LocalizationManager.T("Thưởng: ", "Reward: ") + cur.GetRewardText(),
                19, SurvivalQuestUI.PaperInk, new Vector2(16f, -118f), new Vector2(436f, 36f), TextAlignmentOptions.MidlineLeft);
            rew.fontStyle = FontStyles.Bold;
            rew.enableAutoSizing = true; rew.fontSizeMin = 15f; rew.fontSizeMax = 19f;

            SurvivalQuestUI.Button(card.transform, "Btn_ClaimJourney",
                journeyClaimPending
                    ? LocalizationManager.T("NHẬN", "CLAIM")
                    : LocalizationManager.T("ĐANG LÀM", "ACTIVE"),
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-14f, 14f), new Vector2(158f, 48f),
                journeyClaimPending ? SurvivalQuestUI.ClaimGreen : SurvivalQuestUI.DisabledBtn,
                journeyClaimPending, () =>
                {
                    if (ClaimJourney()) RefreshBookIfOpen();
                });

            y -= 176f;
        }
        else
        {
            GameObject doneCard = SurvivalQuestUI.Panel(parent, "JourneyCompleteCard",
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, y), new Vector2(0f, 102f), new Color(0.86f, 0.93f, 0.80f, 1f));
            SurvivalQuestUI.AddOutline(doneCard, SurvivalQuestUI.ClaimGreen, 2.5f);

            var t = SurvivalQuestUI.Text(doneCard.transform, "DoneMsg",
                LocalizationManager.T("BẠN ĐÃ HOÀN TẤT TOÀN BỘ HÀNH TRÌNH SINH TỒN!", "YOU HAVE COMPLETED THE ENTIRE SURVIVAL JOURNEY!"),
                21, new Color(0.16f, 0.42f, 0.20f), Vector2.zero, Vector2.zero, TextAlignmentOptions.Center);
            SurvivalQuestUI.Stretch(t.rectTransform, new Vector2(14f, 8f), new Vector2(-14f, -8f));
            t.fontStyle = FontStyles.Bold;
            t.textWrappingMode = TextWrappingModes.Normal;
            y -= 114f;
        }

        // 2. Danh sách 12 bước (chữ to rõ, không dùng ký tự [ ] tránh thiếu glyph trên DreamsUnwound)
        float rowH = 31f;
        for (int i = 0; i < SurvivalQuestDatabase.Journey.Length; i++)
        {
            var step = SurvivalQuestDatabase.Journey[i];
            bool done = i < journeyIndex;
            bool current = i == journeyIndex;

            string lineText;
            if (done)
                lineText = $"{i + 1}. {step.GetTitle(step.minTarget)}  - {LocalizationManager.T("XONG", "DONE")}";
            else if (current)
                lineText = $"> {i + 1}. {step.GetTitle(step.minTarget)}";
            else
                lineText = $"{i + 1}. ???";

            Color col = done ? SurvivalQuestUI.PaperFaded
                : (current ? SurvivalQuestUI.PaperDark : new Color(0.56f, 0.48f, 0.37f, 0.92f));

            var row = SurvivalQuestUI.Text(parent, "JStep_" + i, lineText,
                current ? 19 : 17, col, new Vector2(10f, y), new Vector2(624f, rowH), TextAlignmentOptions.MidlineLeft);
            row.enableAutoSizing = true;
            row.fontSizeMin = 14f;
            row.fontSizeMax = current ? 19f : 17f;
            if (current) row.fontStyle = FontStyles.Bold;
            y -= rowH;
        }
    }

    private void BuildDailyRightPage(Transform parent)
    {
        if (parent == null) return;

        float y = 0f;
        const float cardH = 142f;
        const float gap = 10f;

        for (int i = 0; i < dailyIds.Count; i++)
        {
            int capturedIdx = i;
            var def = SurvivalQuestDatabase.FindDaily(dailyIds[i]);
            if (def == null) continue;

            int target = i < dailyTargets.Count ? dailyTargets[i] : def.minTarget;
            int cur = i < dailyProgress.Count ? dailyProgress[i] : 0;
            bool claimed = i < dailyClaimed.Count && dailyClaimed[i];
            bool ready = !claimed && cur >= target;
            float pct = target > 0 ? (float)cur / target : 0f;

            Color cardBg = claimed
                ? new Color(0.86f, 0.82f, 0.72f, 0.85f)
                : (ready ? new Color(0.95f, 0.91f, 0.76f, 1f) : SurvivalQuestUI.PaperCard);

            GameObject card = SurvivalQuestUI.Panel(parent, "DailyCard_" + i,
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, y), new Vector2(0f, cardH), cardBg);
            SurvivalQuestUI.AddOutline(card, ready ? new Color(0.85f, 0.62f, 0.14f, 1f) : new Color(0.46f, 0.34f, 0.20f, 0.85f), 2f);

            string titleStr = claimed
                ? def.GetTitle(target) + "  - " + LocalizationManager.T("XONG", "DONE")
                : def.GetTitle(target);

            var title = SurvivalQuestUI.Text(card.transform, "Title",
                titleStr, 21, claimed ? SurvivalQuestUI.PaperFaded : SurvivalQuestUI.PaperDark,
                new Vector2(16f, -10f), new Vector2(612f, 36f), TextAlignmentOptions.MidlineLeft);
            title.fontStyle = FontStyles.Bold;
            title.enableAutoSizing = true; title.fontSizeMin = 16f; title.fontSizeMax = 21f;

            SurvivalQuestUI.ProgressBar(card.transform, "Bar",
                new Vector2(16f, -54f), new Vector2(336f, 20f), pct,
                claimed ? SurvivalQuestUI.PaperFaded : (ready ? SurvivalQuestUI.ClaimGreen : SurvivalQuestUI.QuestBlue));

            var pTxt = SurvivalQuestUI.Text(card.transform, "Prog",
                $"{cur}/{target}", 20, SurvivalQuestUI.PaperDark,
                new Vector2(362f, -49f), new Vector2(104f, 32f), TextAlignmentOptions.MidlineLeft);
            pTxt.fontStyle = FontStyles.Bold;

            var rewTxt = SurvivalQuestUI.Text(card.transform, "Reward",
                LocalizationManager.T("Thưởng: ", "Reward: ") + def.GetRewardText(),
                18, SurvivalQuestUI.PaperInk, new Vector2(16f, -92f), new Vector2(436f, 34f), TextAlignmentOptions.MidlineLeft);
            rewTxt.fontStyle = FontStyles.Bold;
            rewTxt.enableAutoSizing = true; rewTxt.fontSizeMin = 14f; rewTxt.fontSizeMax = 18f;

            string btnLbl = claimed
                ? LocalizationManager.T("ĐÃ NHẬN", "CLAIMED")
                : (ready ? LocalizationManager.T("NHẬN", "CLAIM") : LocalizationManager.T("CHƯA XONG", "IN PROG."));

            SurvivalQuestUI.Button(card.transform, "Btn_ClaimDaily_" + i, btnLbl,
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-14f, 14f), new Vector2(158f, 48f),
                ready ? SurvivalQuestUI.ClaimGreen : SurvivalQuestUI.DisabledBtn,
                ready, () =>
                {
                    if (ClaimDaily(capturedIdx)) RefreshBookIfOpen();
                });

            y -= (cardH + gap);
        }

        // Thẻ Thưởng Phụ khi xong cả 3 nhiệm vụ Hằng Ngày
        int doneCount = 0;
        for (int i = 0; i < dailyIds.Count; i++)
        {
            if (i < dailyProgress.Count && i < dailyTargets.Count && dailyProgress[i] >= dailyTargets[i]) doneCount++;
        }
        bool bonusReady = IsDailyBonusReadyToClaim();

        GameObject bonusCard = SurvivalQuestUI.Panel(parent, "DailyBonusCard",
            new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0f, y - 4f), new Vector2(0f, 106f),
            bonusReady ? new Color(0.96f, 0.90f, 0.70f, 1f) : new Color(0.88f, 0.82f, 0.70f, 1f));
        SurvivalQuestUI.AddOutline(bonusCard, bonusReady ? new Color(0.85f, 0.62f, 0.14f, 1f) : SurvivalQuestUI.PaperDark, 2f);

        var bTitle = SurvivalQuestUI.Text(bonusCard.transform, "BonusTitle",
            LocalizationManager.T($"THƯỞNG HẰNG NGÀY ({doneCount}/{SurvivalQuestDatabase.DAILY_COUNT})",
                                  $"DAILY BONUS ({doneCount}/{SurvivalQuestDatabase.DAILY_COUNT})"),
            19, SurvivalQuestUI.PaperDark, new Vector2(16f, -12f), new Vector2(436f, 34f), TextAlignmentOptions.MidlineLeft);
        bTitle.fontStyle = FontStyles.Bold;
        bTitle.enableAutoSizing = true; bTitle.fontSizeMin = 15f; bTitle.fontSizeMax = 19f;

        var bRew = SurvivalQuestUI.Text(bonusCard.transform, "BonusRew",
            $"+{SurvivalQuestDatabase.DAILY_BONUS_EXP} EXP  +{SurvivalQuestDatabase.DAILY_BONUS_AMOUNT} {SurvivalInventorySystem.GetItemNameVN(SurvivalQuestDatabase.DAILY_BONUS_ITEM)}",
            19, SurvivalQuestUI.QuestBlue, new Vector2(16f, -52f), new Vector2(436f, 36f), TextAlignmentOptions.MidlineLeft);
        bRew.fontStyle = FontStyles.Bold;
        bRew.enableAutoSizing = true; bRew.fontSizeMin = 15f; bRew.fontSizeMax = 19f;

        string bonusLbl = dailyBonusClaimed
            ? LocalizationManager.T("ĐÃ NHẬN", "CLAIMED")
            : (bonusReady ? LocalizationManager.T("NHẬN", "CLAIM") : $"{doneCount}/{SurvivalQuestDatabase.DAILY_COUNT}");

        SurvivalQuestUI.Button(bonusCard.transform, "Btn_ClaimBonus", bonusLbl,
            new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
            new Vector2(-14f, 0f), new Vector2(158f, 48f),
            bonusReady ? SurvivalQuestUI.ClaimGreen : SurvivalQuestUI.DisabledBtn,
            bonusReady, () =>
            {
                if (ClaimDailyBonus()) RefreshBookIfOpen();
            });

        // Dòng ghi chú thời điểm làm mới ở chân trang
        var foot = SurvivalQuestUI.Text(parent, "DailyResetNote",
            LocalizationManager.T($"Làm mới vào Bình Minh Ngày {dailyDay + 1}", $"Resets at Dawn of Day {dailyDay + 1}"),
            17, SurvivalQuestUI.PaperFaded, new Vector2(0f, y - 118f), new Vector2(644f, 32f), TextAlignmentOptions.Center);
        foot.fontStyle = FontStyles.Italic;
    }

    private void RefreshBookIfOpen()
    {
        SurvivalCraftingSystem.Instance?.RefreshEncyclopediaIfOpen();
    }

    // ─── LƯU & TẢI TRẠNG THÁI (SURVIVAL_WORLD_SAVE.JSON) ────────────────────

    public SurvivalQuestSaveData ExportState()
    {
        return new SurvivalQuestSaveData
        {
            initialized = true,
            journeyIndex = journeyIndex,
            journeyProgress = journeyProgress,
            journeyClaimPending = journeyClaimPending,
            dailyDay = dailyDay,
            dailyIds = new List<string>(dailyIds),
            dailyTargets = new List<int>(dailyTargets),
            dailyProgress = new List<int>(dailyProgress),
            dailyClaimed = new List<bool>(dailyClaimed),
            dailyBonusClaimed = dailyBonusClaimed,
            systemTrackCounts = (int[])systemTrackCounts.Clone(),
            systemTrackClaimedMask = (int[])systemTrackClaimedMask.Clone(),
            endlessCompleted = endlessCompleted,
            endlessNextNumber = endlessNextNumber,
            endlessSlotNumbers = (int[])endlessSlotNumbers.Clone(),
            endlessSlotProgress = (int[])endlessSlotProgress.Clone()
        };
    }

    public void ImportState(SurvivalQuestSaveData data)
    {
        hasImportedState = true;
        int currentDay = GetCurrentGameDay();

        if (data == null || !data.initialized)
        {
            journeyIndex = 0;
            journeyProgress = 0;
            journeyClaimPending = false;
            RollDailyForDay(currentDay, autoGrantUnclaimed: false, showPopup: false);
            NotifyChanged();
            return;
        }

        journeyIndex = Mathf.Clamp(data.journeyIndex, 0, SurvivalQuestDatabase.Journey.Length);
        journeyProgress = Mathf.Max(0, data.journeyProgress);
        journeyClaimPending = data.journeyClaimPending && !IsJourneyComplete;

        if (data.dailyDay == currentDay && data.dailyIds != null && data.dailyIds.Count == SurvivalQuestDatabase.DAILY_COUNT)
        {
            dailyDay = data.dailyDay;
            dailyIds.Clear(); dailyIds.AddRange(data.dailyIds);
            dailyTargets.Clear();
            dailyProgress.Clear();
            dailyClaimed.Clear();
            for (int i = 0; i < dailyIds.Count; i++)
            {
                var def = SurvivalQuestDatabase.FindDaily(dailyIds[i]);
                int fallbackTarget = def != null ? def.minTarget : 1;
                dailyTargets.Add(data.dailyTargets != null && i < data.dailyTargets.Count ? Mathf.Max(1, data.dailyTargets[i]) : fallbackTarget);
                dailyProgress.Add(data.dailyProgress != null && i < data.dailyProgress.Count ? Mathf.Max(0, data.dailyProgress[i]) : 0);
                dailyClaimed.Add(data.dailyClaimed != null && i < data.dailyClaimed.Count && data.dailyClaimed[i]);
            }
            dailyBonusClaimed = data.dailyBonusClaimed;
        }
        else
        {
            // Khác ngày hoặc dữ liệu cũ chưa có daily -> bốc lại cho ngày hiện tại
            RollDailyForDay(currentDay, autoGrantUnclaimed: false, showPopup: false);
        }

        // Khôi phục 500 Nhiệm Vụ Hệ Thống (tương thích ngược với save cũ chưa có trường này)
        Array.Clear(systemTrackCounts, 0, systemTrackCounts.Length);
        Array.Clear(systemTrackClaimedMask, 0, systemTrackClaimedMask.Length);
        if (data.systemTrackCounts != null)
        {
            int len = Mathf.Min(systemTrackCounts.Length, data.systemTrackCounts.Length);
            for (int i = 0; i < len; i++) systemTrackCounts[i] = Mathf.Max(0, data.systemTrackCounts[i]);
        }
        if (data.systemTrackClaimedMask != null)
        {
            int len = Mathf.Min(systemTrackClaimedMask.Length, data.systemTrackClaimedMask.Length);
            for (int i = 0; i < len; i++) systemTrackClaimedMask[i] = data.systemTrackClaimedMask[i];
        }

        // Khôi phục 3 Hợp Đồng Vô Hạn
        endlessCompleted = Mathf.Max(0, data.endlessCompleted);
        endlessNextNumber = Mathf.Max(4, data.endlessNextNumber);
        if (data.endlessSlotNumbers != null && data.endlessSlotNumbers.Length == ENDLESS_SLOT_COUNT)
        {
            for (int s = 0; s < ENDLESS_SLOT_COUNT; s++)
            {
                endlessSlotNumbers[s] = Mathf.Max(1, data.endlessSlotNumbers[s]);
                endlessSlotProgress[s] = (data.endlessSlotProgress != null && s < data.endlessSlotProgress.Length)
                    ? Mathf.Max(0, data.endlessSlotProgress[s]) : 0;
                endlessSlotDefs[s] = null;
            }
        }
        EnsureEndlessSlotsReady();

        NotifyChanged();
    }

    // ─── CÔNG CỤ DEBUG (CHỈ CHO EDITOR MENU TRONG PLAY MODE) ───────────────

    public void DebugCompleteCurrentJourneyStep()
    {
        if (IsJourneyComplete) return;
        var def = SurvivalQuestDatabase.Journey[journeyIndex];
        journeyProgress = def.minTarget;
        journeyClaimPending = true;
        AnnounceCompleted(def, def.minTarget);
        NotifyChanged();
        SurvivalWorldSaveManager.Instance?.SaveWorldState();
    }

    public void DebugForceNewDay()
    {
        int nextDay = Mathf.Max(dailyDay + 1, GetCurrentGameDay() + 1);
        if (SurvivalDayNightCycle.Instance != null)
        {
            SurvivalDayNightCycle.Instance.RestoreTime(nextDay, 0.28f);
        }
        RollDailyForDay(nextDay, autoGrantUnclaimed: true, showPopup: true);
        NotifyChanged();
        SurvivalWorldSaveManager.Instance?.SaveWorldState();
    }

    public void DebugResetAllQuests()
    {
        journeyIndex = 0;
        journeyProgress = 0;
        journeyClaimPending = false;
        Array.Clear(systemTrackCounts, 0, systemTrackCounts.Length);
        Array.Clear(systemTrackClaimedMask, 0, systemTrackClaimedMask.Length);
        endlessCompleted = 0;
        endlessNextNumber = 4;
        for (int s = 0; s < ENDLESS_SLOT_COUNT; s++)
        {
            endlessSlotNumbers[s] = s + 1;
            endlessSlotProgress[s] = 0;
            endlessSlotDefs[s] = null;
        }
        EnsureEndlessSlotsReady();
        RollDailyForDay(GetCurrentGameDay(), autoGrantUnclaimed: false, showPopup: false);
        NotifyChanged();
        SurvivalWorldSaveManager.Instance?.SaveWorldState();
    }

    // ─── TIỆN ÍCH NỘI BỘ ────────────────────────────────────────────────────

    private void AnnounceCompleted(SurvivalQuestDef def, int target)
    {
        if (SoundManager.Instance != null) SoundManager.Instance.PlaySurvivalQuestVictoryMusic();
        SurvivalQuestTrackerHUD.EnsureInstance()?.ShowQuestCompleted(def, target);
    }

    private void ShowWorldPopup(string msg, Color color)
    {
        if (cachedPlayer == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null) cachedPlayer = p.transform;
        }
        if (cachedPlayer != null)
        {
            DamagePopup.CreateText(cachedPlayer.position + new Vector3(0f, 2.25f, 0f), msg, color);
        }
    }

    private void NotifyChanged()
    {
        OnQuestStateChanged?.Invoke();
    }
}
