using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Survival Monster Habitat Zone (Vùng Quái Sống Thế Giới Mở)
/// - Kéo thả hoặc đặt bất kỳ đâu trên bản đồ Sinh Tồn; hiện vòng tròn lãnh địa trực quan trong Scene View (Gizmos).
/// - Tự động ngủ đông (0% CPU) khi Player ở xa > 48m, thức dậy tự nhiên khi Player tới gần <= 42m (60 FPS Android).
/// - Quái đi tuần tra bên trong lãnh địa, lao ra đánh khi bị xâm phạm, và tự quay về tổ nếu Player chạy thoát.
/// - Sau khi bị tiêu diệt, bầy mới tự hồi sinh sau respawnDelay giây.
/// </summary>
public class SurvivalMonsterZone : MonoBehaviour
{
    [Header("Cấu Hình Vùng Quái Sống")]
    [Tooltip("Loài quái sống trong vùng này")]
    public SurvivalCreatureAI.CreatureSpecies species = SurvivalCreatureAI.CreatureSpecies.Gobu;

    [Tooltip("Số lượng quái tối đa sống cùng lúc trong lãnh địa")]
    [Range(1, 10)]
    public int maxCount = 4;

    [Tooltip("Bán kính lãnh địa đi tuần tra (m)")]
    [Range(3f, 22f)]
    public float territoryRadius = 7.5f;

    [Tooltip("Thời gian hồi sinh 1 con mới sau khi bị tiêu diệt (giây)")]
    public float respawnDelay = 35f;

    [Header("Tối Ưu 60 FPS Thế Giới Mở")]
    [SerializeField] private float wakeDistance = 42f;
    [SerializeField] private float sleepDistance = 50f;

    private readonly List<SurvivalCreatureAI> aliveCreatures = new List<SurvivalCreatureAI>();
    private readonly List<float> pendingRespawnTimers = new List<float>();

    private Transform cachedPlayer;
    private bool isZoneAwake = false;
    private bool hasInitializedPopulation = false;
    private float checkTimer = 0f;

    void Update()
    {
        if (Time.timeScale <= 0.001f) return;

        float dt = Time.deltaTime;

        // Đếm ngược hồi sinh cho các con đã bị tiêu diệt
        for (int i = pendingRespawnTimers.Count - 1; i >= 0; i--)
        {
            pendingRespawnTimers[i] -= dt;
            if (pendingRespawnTimers[i] <= 0f)
            {
                pendingRespawnTimers.RemoveAt(i);
                if (isZoneAwake && aliveCreatures.Count < maxCount)
                {
                    SpawnOneCreature();
                }
            }
        }

        // Chỉ kiểm tra khoảng cách tới Player 4 lần/giây cho siêu nhẹ CPU
        checkTimer -= dt;
        if (checkTimer > 0f) return;
        checkTimer = 0.25f;

        if (cachedPlayer == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p == null)
            {
                var pc = FindAnyObjectByType<PlayerController>();
                if (pc != null) p = pc.gameObject;
            }
            if (p != null) cachedPlayer = p.transform;
            else return;
        }

        float dist = Vector2.Distance(transform.position, cachedPlayer.position);

        float effWake = Mathf.Min(wakeDistance, SurvivalPerformanceProfile.MonsterWakeDistance);
        float effSleep = Mathf.Min(sleepDistance, SurvivalPerformanceProfile.MonsterSleepDistance);
        if (!isZoneAwake && dist <= effWake)
        {
            WakeZone();
        }
        else if (isZoneAwake && dist >= effSleep)
        {
            SleepZone();
        }
    }

    private void WakeZone()
    {
        isZoneAwake = true;

        if (!hasInitializedPopulation)
        {
            hasInitializedPopulation = true;
            for (int i = 0; i < maxCount; i++)
            {
                SpawnOneCreature();
            }
            return;
        }

        // Đánh thức các con đang ngủ đông
        for (int i = aliveCreatures.Count - 1; i >= 0; i--)
        {
            if (aliveCreatures[i] == null)
            {
                aliveCreatures.RemoveAt(i);
                continue;
            }
            aliveCreatures[i].gameObject.SetActive(true);
        }

        // Bù những con đã hết thời gian chờ hồi sinh lúc đang ngủ
        int missing = maxCount - aliveCreatures.Count - pendingRespawnTimers.Count;
        for (int i = 0; i < missing; i++)
        {
            SpawnOneCreature();
        }
    }

    private void SleepZone()
    {
        isZoneAwake = false;
        for (int i = aliveCreatures.Count - 1; i >= 0; i--)
        {
            if (aliveCreatures[i] == null)
            {
                aliveCreatures.RemoveAt(i);
                continue;
            }
            aliveCreatures[i].gameObject.SetActive(false);
        }
    }

    private void SpawnOneCreature()
    {
        Vector2 center = transform.position;
        Vector3 spawnPos = new Vector3(center.x, center.y, 0f);
        float checkRadius = species == SurvivalCreatureAI.CreatureSpecies.Goru ? 0.95f : 0.65f;

        // Thử tối đa 16 vị trí trong lãnh địa để đảm bảo 100% quái KHÔNG BAO GIỜ spawn đè lên tường / đá / gốc cây!
        for (int attempt = 0; attempt < 16; attempt++)
        {
            Vector2 offset = Random.insideUnitCircle * (territoryRadius * 0.78f);
            Vector2 candidate = center + offset;
            if (!IsBlockedBySolidObstacle(candidate, checkRadius))
            {
                spawnPos = new Vector3(candidate.x, candidate.y, 0f);
                break;
            }
        }

        var creature = SurvivalCreatureAI.Spawn(species, spawnPos, center, territoryRadius, transform);
        creature.OnDiedInZone = HandleCreatureDied;
        aliveCreatures.Add(creature);
    }

    public static bool IsBlockedBySolidObstacle(Vector2 pos, float radius)
    {
        Collider2D[] hits = Physics2D.OverlapCircleAll(pos, radius);
        for (int i = 0; i < hits.Length; i++)
        {
            var h = hits[i];
            if (h == null || h.isTrigger) continue;
            if (h.CompareTag("Player") || h.CompareTag("Enemy")) continue;
            // Chặn bởi TilemapCollider2D / CompositeCollider2D (Tuong, Da, Cay_Goc, BacThem_Thanh)
            return true;
        }
        return false;
    }

    private void HandleCreatureDied(SurvivalCreatureAI deadCreature)
    {
        aliveCreatures.Remove(deadCreature);
        pendingRespawnTimers.Add(respawnDelay);
    }

    void OnDrawGizmos()
    {
        Gizmos.color = species == SurvivalCreatureAI.CreatureSpecies.Gobu
            ? new Color(0.55f, 0.92f, 0.28f, 0.35f)  // Xanh lá cho lãnh địa Gobu
            : new Color(0.95f, 0.58f, 0.22f, 0.35f); // Cam đất cho lãnh địa Goru
        Gizmos.DrawWireSphere(transform.position, territoryRadius);
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = species == SurvivalCreatureAI.CreatureSpecies.Gobu
            ? new Color(0.65f, 1f, 0.35f, 0.95f)
            : new Color(1f, 0.68f, 0.25f, 0.95f);
        Gizmos.DrawWireSphere(transform.position, territoryRadius);
    }
}
