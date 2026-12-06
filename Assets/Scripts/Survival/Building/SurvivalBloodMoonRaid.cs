using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Hệ Thống Đột Kích Đêm Trăng Máu (SurvivalBloodMoonRaid):
/// - Vào đêm Trăng Máu (Ngày 8, 16, 24...), nếu Player đang ở gần nhà (< 20m):
///   sinh 1 đợt 2-4 Gobu/Goru cách nhà 14-18m tiến tới phá tường/cửa.
/// - Ngủ đông khi Player đi xa > 50m, tự biến mất khi Bình Minh đến.
/// - Sống sót qua đêm đột kích -> SurvivalQuestEvents.Raise(RaidSurvived).
/// </summary>
public class SurvivalBloodMoonRaid : MonoBehaviour
{
    public static SurvivalBloodMoonRaid Instance { get; private set; }

    private readonly List<SurvivalCreatureAI> activeRaiders = new List<SurvivalCreatureAI>(8);
    private Transform cachedPlayerTf;
    private int lastRaidDayNumber = -1;
    private bool raidActiveTonight = false;
    private float checkTimer = 0f;

    public static SurvivalBloodMoonRaid EnsureInstance()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene()) return null;
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<SurvivalBloodMoonRaid>();
        if (existing != null)
        {
            Instance = existing;
            return Instance;
        }
        GameObject go = new GameObject("SurvivalBloodMoonRaid");
        Instance = go.AddComponent<SurvivalBloodMoonRaid>();
        return Instance;
    }

    private void Awake()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene())
        {
            Destroy(gameObject);
            return;
        }
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        SurvivalDayNightCycle.OnNewDay += HandleNewDay;
    }

    private void OnDestroy()
    {
        SurvivalDayNightCycle.OnNewDay -= HandleNewDay;
        if (Instance == this) Instance = null;
    }

    private void HandleNewDay(int newDay)
    {
        if (raidActiveTonight)
        {
            raidActiveTonight = false;
            ClearAllRaiders();
            if (!PlayerHealth.IsPlayerDead)
            {
                SurvivalQuestEvents.Raise(SurvivalQuestEventType.RaidSurvived, 1);
                SurvivalInventorySystem.Instance?.ShowToast(LocalizationManager.T(
                    "BÌNH MINH ĐÃ ĐẾN! Bạn đã sống sót qua đợt đột kích Trăng Máu!",
                    "DAWN ARRIVED! You survived the Blood Moon raid!"));
            }
        }
    }

    private void Update()
    {
        if (!SurvivalWorldSaveManager.IsSurvivalScene() || Time.timeScale <= 0.001f) return;

        checkTimer -= Time.deltaTime;
        if (checkTimer > 0f) return;
        checkTimer = 1.0f; // 1 Hz siêu nhẹ cho Android

        if (cachedPlayerTf == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null) cachedPlayerTf = p.transform;
            else return;
        }

        // Quản lý ngủ đông cho các quái đột kích nếu Player đi xa > 50m
        if (activeRaiders.Count > 0)
        {
            Vector2 pPos = cachedPlayerTf.position;
            for (int i = activeRaiders.Count - 1; i >= 0; i--)
            {
                var r = activeRaiders[i];
                if (r == null)
                {
                    activeRaiders.RemoveAt(i);
                    continue;
                }
                float d = Vector2.Distance(pPos, r.transform.position);
                bool shouldBeActive = d <= 50f;
                if (r.gameObject.activeSelf != shouldBeActive)
                    r.gameObject.SetActive(shouldBeActive);
            }
        }

        // Kiểm tra điều kiện kích hoạt đợt đột kích đêm Trăng Máu
        if (PlayerHealth.IsPlayerDead || SurvivalIndoorDoorPortal.IsPlayerIndoors) return;
        if (!SurvivalDayNightCycle.IsNightTime) return;
        if (SurvivalStatusSystem.Instance == null ||
            SurvivalStatusSystem.Instance.CurrentMoonPhase != SurvivalMoonPhase.BloodMoon)
            return;

        int day = SurvivalDayNightCycle.Instance != null ? SurvivalDayNightCycle.Instance.DayNumber : 1;
        if (lastRaidDayNumber == day) return;

        var grid = SurvivalBuildingGrid.Instance;
        if (grid == null || !grid.HasAnyPieceNear(cachedPlayerTf.position, 20f)) return;

        // Kích hoạt đột kích 2-4 Gobu/Goru cách nhà 14-18m
        lastRaidDayNumber = day;
        raidActiveTonight = true;
        SpawnRaidWave(cachedPlayerTf.position);
    }

    private void SpawnRaidWave(Vector2 center)
    {
        int count = Random.Range(2, 5); // 2..4 con
        int spawned = 0;

        for (int i = 0; i < count; i++)
        {
            var species = (i == count - 1 && Random.value < 0.45f)
                ? SurvivalCreatureAI.CreatureSpecies.Goru
                : SurvivalCreatureAI.CreatureSpecies.Gobu;

            float checkRadius = species == SurvivalCreatureAI.CreatureSpecies.Goru ? 0.95f : 0.65f;
            Vector3 spawnPos = Vector3.zero;
            bool foundSpot = false;

            for (int attempt = 0; attempt < 18; attempt++)
            {
                float ang = Random.Range(0f, Mathf.PI * 2f);
                float dist = Random.Range(14f, 18f);
                Vector2 cand = center + new Vector2(Mathf.Cos(ang) * dist, Mathf.Sin(ang) * dist);
                if (!InteractivePixelWater2D.IsAnyPointInWater(cand, 0.08f) &&
                    !SurvivalMonsterZone.IsBlockedBySolidObstacle(cand, checkRadius))
                {
                    spawnPos = new Vector3(cand.x, cand.y, 0f);
                    foundSpot = true;
                    break;
                }
            }

            if (!foundSpot) continue;

            var raider = SurvivalCreatureAI.Spawn(species, spawnPos, center, 16f, transform);
            raider.IsBloodMoonRaider = true;
            activeRaiders.Add(raider);
            spawned++;
        }

        if (spawned > 0)
        {
            SurvivalInventorySystem.Instance?.ShowToast(LocalizationManager.T(
                $"TRĂNG MÁU ĐỘT KÍCH! {spawned} quái vật đang tiến về căn cứ của bạn!",
                $"BLOOD MOON RAID! {spawned} monsters are marching toward your base!"));
        }
    }

    private void ClearAllRaiders()
    {
        for (int i = activeRaiders.Count - 1; i >= 0; i--)
        {
            if (activeRaiders[i] != null) Destroy(activeRaiders[i].gameObject);
        }
        activeRaiders.Clear();
    }
}
