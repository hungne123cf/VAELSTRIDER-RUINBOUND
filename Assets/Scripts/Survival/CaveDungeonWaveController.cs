using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Bộ Điều Khiển Hầm Ngục 4 Đợt Quái + Boss Cự Thạch Cơ Giới (Tâm Hang) + 10 Phân Thân + Hố Vực Thẳm
/// - Kiểm tra Physics2D.OverlapCircleAll trước khi sinh quái -> TUYỆT ĐỐI KHÔNG BAO GIỜ DÍNH TƯỜNG / TƯỢNG!
/// - Hỗ trợ cơ chế Boss gỡ từng khối địa hình 2×2 tạo Hố Vực Thẳm:
///   + Vị trí trung tâm Boss đứng vĩnh viễn không bao giờ bị gỡ.
///   + Player bước lọt vào hố vực (không Dash) -> rơi xuống và TỬ TRẬN NGAY LẬP TỨC bất kể còn bao nhiêu HP / Giáp Ảo!
///   + Tự động khôi phục nguyên vẹn sàn hang khi thắng hoặc khi trận reset.
/// </summary>
public class CaveDungeonWaveController : MonoBehaviour
{
    public static CaveDungeonWaveController Instance { get; private set; }

    [Header("Liên Kết Trong Scene (Gán Sẵn Ở Edit Mode)")]
    [SerializeField] private SurvivalIndoorDoorPortal exitDoorPortal;
    [SerializeField] private Vector2 arenaMin = new Vector2(-335f, 424f);
    [SerializeField] private Vector2 arenaMax = new Vector2(-305f, 441f);
    [SerializeField] private Vector2 bossSpawnPos = new Vector2(-320f, 432.5f);

    [Header("Cấu Hình Hầm Ngục")]
    [SerializeField] private int monstersPerWave = 10;
    [SerializeField] private int bossMaxHp = 55000;

    private enum EncounterState { Idle, WaveRunning, BossFighting, MiniClonesFighting, Cleared }
    private EncounterState state = EncounterState.Idle;

    private int currentWaveIndex = 0;
    private readonly List<CaveDungeonMonsterAI> aliveMonsters = new List<CaveDungeonMonsterAI>();
    private readonly List<CaveMiniMechaGolem> aliveMiniGolems = new List<CaveMiniMechaGolem>();
    private CaveBossMechaGolem activeBoss;
    private Coroutine encounterRoutine;

    // Hệ thống Gỡ Địa Hình & Hố Vực Thẳm
    private Tilemap interiorFloorTm;
    private readonly List<(Vector3Int cell, TileBase originalTile)> rippedFloorTiles = new List<(Vector3Int, TileBase)>();
    private readonly HashSet<Vector3Int> rippedCellSet = new HashSet<Vector3Int>();
    private readonly List<Rect> activeVoidPits = new List<Rect>();
    private readonly List<GameObject> activeVoidPitVisuals = new List<GameObject>();
    private bool isPlayerFallingInAbyss = false;

    // HUD Wave song ngữ VI/EN
    private Canvas waveHudCanvas;
    private GameObject waveBannerObj;
    private TextMeshProUGUI waveStatusText;

    private void Awake()
    {
        Instance = this;
    }

    private void OnEnable()
    {
        LocalizationManager.OnLanguageChanged += RefreshWaveHudText;
    }

    private void OnDisable()
    {
        LocalizationManager.OnLanguageChanged -= RefreshWaveHudText;
    }

    private void OnDestroy()
    {
        RestoreAllRippedTerrain();
        if (Instance == this) Instance = null;
        if (waveHudCanvas != null) Destroy(waveHudCanvas.gameObject);
    }

    private void Update()
    {
        if (state == EncounterState.WaveRunning || state == EncounterState.BossFighting || state == EncounterState.MiniClonesFighting)
        {
            if (PlayerHealth.IsPlayerDead)
            {
                ResetEncounter();
                return;
            }

            if (activeVoidPits.Count > 0 && !isPlayerFallingInAbyss)
            {
                CheckPlayerFallInVoidPit();
            }
        }
    }

    public static void NotifyPlayerEnteredCave()
    {
        var ctrl = Instance ?? FindAnyObjectByType<CaveDungeonWaveController>();
        if (ctrl != null) ctrl.StartEncounterIfNeeded();
    }

    public void StartEncounterIfNeeded()
    {
        if (state == EncounterState.WaveRunning || state == EncounterState.BossFighting || state == EncounterState.MiniClonesFighting)
            return;

        ResetEncounter();
        state = EncounterState.WaveRunning;
        currentWaveIndex = 0;

        if (exitDoorPortal != null)
        {
            exitDoorPortal.SetCombatLocked(true,
                "Hạ gục hết 4 đợt quái, Boss & 10 phân thân mới được giải mã ra ngoài!",
                "Defeat all 4 waves, the Boss & 10 clones to unlock the exit!");
        }

        EnsureWaveHud();
        if (waveBannerObj != null) waveBannerObj.SetActive(true);

        if (SoundManager.Instance != null)
        {
            SoundManager.Instance.PlayBossWarning();
            SoundManager.Instance.SetSurvivalCaveCombatMusic(true);
        }
        encounterRoutine = StartCoroutine(RunDungeonWavesRoutine());
    }

    private void ResetEncounter()
    {
        if (encounterRoutine != null)
        {
            StopCoroutine(encounterRoutine);
            encounterRoutine = null;
        }

        for (int i = 0; i < aliveMonsters.Count; i++)
            if (aliveMonsters[i] != null) Destroy(aliveMonsters[i].gameObject);
        aliveMonsters.Clear();

        for (int i = 0; i < aliveMiniGolems.Count; i++)
            if (aliveMiniGolems[i] != null) Destroy(aliveMiniGolems[i].gameObject);
        aliveMiniGolems.Clear();

        if (activeBoss != null)
        {
            Destroy(activeBoss.gameObject);
            activeBoss = null;
        }

        RestoreAllRippedTerrain();
        isPlayerFallingInAbyss = false;

        if (waveBannerObj != null) waveBannerObj.SetActive(false);
        state = EncounterState.Idle;
    }

    // =========================================================================
    // TÌM VỊ TRÍ SINH QUÁI AN TOÀN (CHỐNG DÍNH TƯỜNG / TƯỢNG / CỘT 100%)
    // =========================================================================
    private Vector3 FindSafeSpawnPos(float minYOffset)
    {
        Vector2 center = (arenaMin + arenaMax) * 0.5f;
        for (int attempt = 0; attempt < 45; attempt++)
        {
            float x = Random.Range(arenaMin.x + 1.8f, arenaMax.x - 1.8f);
            float y = Random.Range(arenaMin.y + minYOffset, arenaMax.y - 1.8f);
            Vector2 cand = new Vector2(x, y);

            // Kiểm tra không chạm bất kỳ tường/tượng/cột cứng nào
            Collider2D[] hits = Physics2D.OverlapCircleAll(cand, 1.05f);
            bool blocked = false;
            for (int i = 0; i < hits.Length; i++)
            {
                if (hits[i] == null || hits[i].isTrigger) continue;
                if (hits[i].CompareTag("Player") || hits[i].CompareTag("Enemy")) continue;
                blocked = true;
                break;
            }
            if (!blocked) return new Vector3(x, y, 0f);
        }
        // Fallback an toàn ngay hành lang trung tâm
        return new Vector3(center.x + Random.Range(-2f, 2f), center.y, 0f);
    }

    private IEnumerator RunDungeonWavesRoutine()
    {
        CaveDungeonMonsterAI.MonsterType[] waveTypes =
        {
            CaveDungeonMonsterAI.MonsterType.FlyingEye,
            CaveDungeonMonsterAI.MonsterType.Goblin,
            CaveDungeonMonsterAI.MonsterType.Mushroom,
            CaveDungeonMonsterAI.MonsterType.Skeleton
        };

        Rect roomRect = new Rect(arenaMin.x, arenaMin.y, arenaMax.x - arenaMin.x, arenaMax.y - arenaMin.y);

        for (int w = 0; w < waveTypes.Length; w++)
        {
            currentWaveIndex = w;
            RefreshWaveHudText();
            yield return new WaitForSeconds(1.3f);

            for (int i = 0; i < monstersPerWave; i++)
            {
                Vector3 spawnPos = FindSafeSpawnPos(5.5f);
                GameObject mGo = new GameObject($"CaveMonster_W{w + 1}_{waveTypes[w]}_{i + 1}");
                mGo.transform.position = spawnPos;
                var ai = mGo.AddComponent<CaveDungeonMonsterAI>();
                ai.Initialize(waveTypes[w], roomRect, HandleMonsterDied);
                aliveMonsters.Add(ai);
                RefreshWaveHudText();

                yield return new WaitForSeconds(0.18f);
            }

            while (aliveMonsters.Count > 0)
            {
                aliveMonsters.RemoveAll(m => m == null);
                RefreshWaveHudText();
                yield return new WaitForSeconds(0.25f);
            }
        }

        // HẾT 4 ĐỢT QUÁI -> TRIỆU HỒI BOSS KHỔNG LỒ TẠI CHÍNH GIỮA TÂM HANG!
        state = EncounterState.BossFighting;
        RefreshWaveHudText();
        yield return new WaitForSeconds(1.6f);

        Vector2 trueCenter = (arenaMin + arenaMax) * 0.5f;
        GameObject bossGo = new GameObject("Boss_MechaStoneGolem");
        bossGo.transform.position = new Vector3(trueCenter.x, trueCenter.y, 0f);
        activeBoss = bossGo.AddComponent<CaveBossMechaGolem>();
        activeBoss.Initialize(roomRect, Mathf.Max(55000, bossMaxHp), HandleBossDefeated);

        if (waveBannerObj != null) waveBannerObj.SetActive(false);
    }

    private void HandleMonsterDied(CaveDungeonMonsterAI dead)
    {
        aliveMonsters.Remove(dead);
        RefreshWaveHudText();
    }

    private void HandleBossDefeated()
    {
        activeBoss = null;

        state = EncounterState.MiniClonesFighting;
        aliveMiniGolems.Clear();

        Vector2 center = (arenaMin + arenaMax) * 0.5f;
        float rx = Mathf.Max(4f, (arenaMax.x - arenaMin.x) * 0.40f);
        float ry = Mathf.Max(3f, (arenaMax.y - arenaMin.y) * 0.38f);

        const int cloneCount = 10;
        for (int i = 0; i < cloneCount; i++)
        {
            float angle = (i / (float)cloneCount) * Mathf.PI * 2f;
            Vector3 pos = new Vector3(
                Mathf.Clamp(center.x + Mathf.Cos(angle) * rx, arenaMin.x + 1.4f, arenaMax.x - 1.4f),
                Mathf.Clamp(center.y + Mathf.Sin(angle) * ry, arenaMin.y + 1.6f, arenaMax.y - 1.4f),
                0f
            );

            GameObject miniGo = new GameObject($"MiniMechaGolem_{i + 1:00}");
            miniGo.transform.position = pos;
            var mini = miniGo.AddComponent<CaveMiniMechaGolem>();
            float staggerDelay = 0.85f + (i % 5) * 0.65f;
            mini.Initialize(1200, staggerDelay, HandleMiniGolemDied);
            aliveMiniGolems.Add(mini);
        }

        if (SoundManager.Instance != null) SoundManager.Instance.PlayBossWarning();

        EnsureWaveHud();
        if (waveBannerObj != null) waveBannerObj.SetActive(true);
        RefreshWaveHudText();
    }

    private void HandleMiniGolemDied(CaveMiniMechaGolem dead)
    {
        aliveMiniGolems.Remove(dead);
        aliveMiniGolems.RemoveAll(m => m == null);
        RefreshWaveHudText();

        if (state == EncounterState.MiniClonesFighting && aliveMiniGolems.Count == 0)
        {
            CompleteDungeonVictory();
        }
    }

    private void CompleteDungeonVictory()
    {
        state = EncounterState.Cleared;
        RestoreAllRippedTerrain(); // Khôi phục sàn đá để Player đi ra cửa an toàn!

        if (SoundManager.Instance != null) SoundManager.Instance.PlaySurvivalVictoryMusic();

        Vector3 rewardPos = new Vector3((arenaMin.x + arenaMax.x) * 0.5f, (arenaMin.y + arenaMax.y) * 0.5f, 0f);
        SurvivalLootDrop.Spawn(SurvivalItemType.Iron, rewardPos, 20, 0.55f);
        SurvivalLootDrop.Spawn(SurvivalItemType.StarCrystal, rewardPos, 6, 0.55f);
        if (PlayerLevelSystem.Instance != null) PlayerLevelSystem.Instance.AddExp(250);

        if (exitDoorPortal != null) exitDoorPortal.SetCombatLocked(false);

        EnsureWaveHud();
        if (waveBannerObj != null) waveBannerObj.SetActive(true);
        if (waveStatusText != null)
        {
            waveStatusText.text = LocalizationManager.T(
                "CHIẾN THẮNG! LỐI RA ĐÃ MỞ — HÃY GIẢI MÃ ĐỂ RỜI HANG!",
                "VICTORY! EXIT UNLOCKED — SOLVE THE SEAL TO LEAVE!"
            );
            waveStatusText.color = new Color(0.55f, 1f, 0.65f, 1f);
        }
        StartCoroutine(HideClearedBannerLater());
    }

    // =========================================================================
    // HỆ THỐNG GỠ ĐỊA HÌNH 2×2 & HỐ VỰC THẲM (RƠI XUỐNG CHẾT NGAY BẤT KỂ HP!)
    // =========================================================================
    private Tilemap FindInteriorFloorTilemap()
    {
        if (interiorFloorTm != null) return interiorFloorTm;
        var go = GameObject.Find("RuinNW_InteriorFloor");
        if (go != null) interiorFloorTm = go.GetComponent<Tilemap>();
        return interiorFloorTm;
    }

    public bool TrySelectTerrainChunkToRip(Vector3 bossPos, out Vector3 chunkWorldCenter, out List<Vector3Int> chunkCells, out Sprite rockSprite)
    {
        chunkWorldCenter = Vector3.zero;
        chunkCells = null;
        rockSprite = null;

        Tilemap tm = FindInteriorFloorTilemap();
        if (tm == null) return false;

        // Thử tìm 1 khối 2×2 còn nguyên vẹn:
        // - Cách tâm Boss > 4.4m (VỊ TRÍ BOSS ĐỨNG VĨNH VIỄN KHÔNG BỊ GỠ!)
        // - Tránh sát lối cửa ra phía Nam (y > arenaMin.y + 2.5f)
        // - Không chồng vào tường/tượng/hố cũ
        for (int attempt = 0; attempt < 50; attempt++)
        {
            float wx = Random.Range(arenaMin.x + 1.5f, arenaMax.x - 2.5f);
            float wy = Random.Range(arenaMin.y + 2.8f, arenaMax.y - 2.5f);
            Vector3Int baseCell = tm.WorldToCell(new Vector3(wx, wy, 0f));

            // Căn theo lưới chẵn 2×2 cho đẹp mắt & không lẻ rìa
            Vector3Int c00 = baseCell;
            Vector3Int c10 = baseCell + new Vector3Int(1, 0, 0);
            Vector3Int c01 = baseCell + new Vector3Int(0, 1, 0);
            Vector3Int c11 = baseCell + new Vector3Int(1, 1, 0);

            if (rippedCellSet.Contains(c00) || rippedCellSet.Contains(c10) || rippedCellSet.Contains(c01) || rippedCellSet.Contains(c11))
                continue;

            if (!tm.HasTile(c00) || !tm.HasTile(c10) || !tm.HasTile(c01) || !tm.HasTile(c11))
                continue;

            Vector3 centerW = (tm.GetCellCenterWorld(c00) + tm.GetCellCenterWorld(c11)) * 0.5f;

            // VĨNH VIỄN bảo vệ vùng Boss đứng ở trung tâm!
            if (Vector2.Distance(centerW, bossPos) <= 4.4f) continue;

            // Tránh gỡ đè lên tượng/cột có collider
            Collider2D[] hits = Physics2D.OverlapBoxAll(centerW, new Vector2(1.8f, 1.8f), 0f);
            bool hitWall = false;
            for (int i = 0; i < hits.Length; i++)
            {
                if (hits[i] == null || hits[i].isTrigger) continue;
                if (hits[i].CompareTag("Player") || hits[i].CompareTag("Enemy")) continue;
                hitWall = true;
                break;
            }
            if (hitWall) continue;

            chunkWorldCenter = centerW;
            chunkCells = new List<Vector3Int> { c00, c10, c01, c11 };
            rockSprite = tm.GetSprite(c00);
            return true;
        }
        return false;
    }

    public void CommitRipTerrainChunk(List<Vector3Int> cells, Vector3 worldCenter)
    {
        Tilemap tm = FindInteriorFloorTilemap();
        if (tm == null || cells == null || cells.Count == 0) return;

        for (int i = 0; i < cells.Count; i++)
        {
            Vector3Int c = cells[i];
            TileBase tb = tm.GetTile(c);
            if (tb != null)
            {
                rippedFloorTiles.Add((c, tb));
                rippedCellSet.Add(c);
                tm.SetTile(c, null);
            }
        }

        // Vẽ Hố Vực Thẳm đen sâu có viền đá nứt (nhìn phát biết ngay rơi xuống là chết!)
        CaveBossMechaGolem.EnsureSharedSpritesLoaded();
        GameObject pitGo = new GameObject("CaveAbyssVoidPit");
        pitGo.transform.position = worldCenter;

        // Viền đá tối gãy nứt ngoài
        var rimSr = pitGo.AddComponent<SpriteRenderer>();
        rimSr.sprite = CaveBossMechaGolem.PixelSquare;
        rimSr.color = new Color(0.22f, 0.17f, 0.14f, 1f);
        rimSr.sortingOrder = -436;
        pitGo.transform.localScale = new Vector3(2.02f, 2.02f, 1f);

        // Lòng vực sâu đen kịt bên trong
        GameObject hole = new GameObject("AbyssHole");
        hole.transform.SetParent(pitGo.transform, false);
        hole.transform.localScale = new Vector3(0.86f, 0.86f, 1f);
        var holeSr = hole.AddComponent<SpriteRenderer>();
        holeSr.sprite = CaveBossMechaGolem.PixelSquare;
        holeSr.color = new Color(0.02f, 0.01f, 0.04f, 1f);
        holeSr.sortingOrder = -435;

        activeVoidPitVisuals.Add(pitGo);
        // Vùng rơi chết chuẩn khít lòng hố đen (1.84 x 1.84) -> bước vào là rớt liền!
        activeVoidPits.Add(new Rect(worldCenter.x - 0.92f, worldCenter.y - 0.92f, 1.84f, 1.84f));
    }

    private void CheckPlayerFallInVoidPit()
    {
        GameObject p = GameObject.FindGameObjectWithTag("Player");
        if (p == null || PlayerHealth.IsPlayerDead) return;

        // Cho phép Player dùng Dash lướt qua hố vực!
        var pc = p.GetComponent<PlayerController>();
        if (pc != null && pc.IsDashing()) return;

        // Kiểm tra cả tâm thân lẫn chân thực tế của Player để bước vào hố là rơi NGAY LẬP TỨC!
        Vector2 posCenter = p.transform.position;
        var pSr = p.GetComponent<SpriteRenderer>() ?? p.GetComponentInChildren<SpriteRenderer>();
        Vector2 posFeet = pSr != null
            ? new Vector2(pSr.bounds.center.x, pSr.bounds.min.y + 0.15f)
            : new Vector2(posCenter.x, posCenter.y - 0.2f);

        for (int i = 0; i < activeVoidPits.Count; i++)
        {
            if (activeVoidPits[i].Contains(posCenter) || activeVoidPits[i].Contains(posFeet))
            {
                StartCoroutine(PlayerFallIntoAbyssRoutine(p, activeVoidPits[i].center));
                return;
            }
        }
    }

    private IEnumerator PlayerFallIntoAbyssRoutine(GameObject player, Vector2 pitCenter)
    {
        isPlayerFallingInAbyss = true;
        var pc = player.GetComponent<PlayerController>();
        var rb = player.GetComponent<Rigidbody2D>();
        var pSr = player.GetComponent<SpriteRenderer>() ?? player.GetComponentInChildren<SpriteRenderer>();
        if (pc != null) pc.SetCanMove(false);
        if (rb != null) rb.linearVelocity = Vector2.zero;

        DamagePopup.CreateText(player.transform.position + new Vector3(0f, 1.6f, 0f),
            LocalizationManager.T("RƠI XUỐNG VỰC THẲM!", "FELL INTO THE ABYSS!"),
            new Color(1f, 0.20f, 0.20f));

        Vector3 origScale = player.transform.localScale;
        Quaternion origRot = player.transform.rotation;
        Color origCol = pSr != null ? pSr.color : Color.white;
        Vector3 startPos = player.transform.position;
        Vector3 deepCenter = new Vector3(pitCenter.x, pitCenter.y - 0.25f, startPos.z);

        // 1. Pha trượt chân khựng nhẹ trên miệng hố (0.10s)
        float slipT = 0f;
        while (slipT < 0.10f && player != null)
        {
            slipT += Time.deltaTime;
            float s = slipT / 0.10f;
            player.transform.position = Vector3.Lerp(startPos, new Vector3(pitCenter.x, pitCenter.y + 0.1f, startPos.z), s);
            player.transform.rotation = Quaternion.Euler(0f, 0f, s * 22f);
            yield return null;
        }

        // 2. Pha rơi gia tốc xoáy sâu xuống đáy vực tối (0.58s): rơi nhanh dần + xoay 540° + thu nhỏ dần + chìm bóng tối!
        float t = 0f;
        const float fallDur = 0.58f;
        Vector3 plungeStart = player != null ? player.transform.position : startPos;
        while (t < fallDur && player != null)
        {
            t += Time.deltaTime;
            float u = Mathf.Clamp01(t / fallDur);
            float grav = u * u; // Gia tốc trọng trường chân thực
            player.transform.position = Vector3.Lerp(plungeStart, deepCenter, grav) + new Vector3(0f, -grav * 0.45f, 0f);
            player.transform.rotation = Quaternion.Euler(0f, 0f, 22f + u * 540f);
            player.transform.localScale = Vector3.Lerp(origScale, origScale * 0.08f, grav);
            if (pSr != null)
            {
                pSr.color = Color.Lerp(origCol, new Color(0.06f, 0.04f, 0.10f, 0f), u);
            }
            yield return null;
        }

        // Khôi phục transform & màu trước khi hồi sinh về nhà để Player hiển thị bình thường
        if (player != null)
        {
            player.transform.localScale = origScale;
            player.transform.rotation = origRot;
        }
        if (pSr != null) pSr.color = origCol;

        // TỬ TRẬN NGAY LẬP TỨC BẤT KỂ CÒN BAO NHIÊU HP / GIÁP ẢO!
        var ph = PlayerHealth.Instance ?? FindAnyObjectByType<PlayerHealth>();
        if (ph != null) ph.KillInstantByAbyss();

        isPlayerFallingInAbyss = false;
    }

    private void RestoreAllRippedTerrain()
    {
        Tilemap tm = FindInteriorFloorTilemap();
        if (tm != null)
        {
            for (int i = 0; i < rippedFloorTiles.Count; i++)
                tm.SetTile(rippedFloorTiles[i].cell, rippedFloorTiles[i].originalTile);
        }
        rippedFloorTiles.Clear();
        rippedCellSet.Clear();
        activeVoidPits.Clear();

        for (int i = 0; i < activeVoidPitVisuals.Count; i++)
            if (activeVoidPitVisuals[i] != null) Destroy(activeVoidPitVisuals[i]);
        activeVoidPitVisuals.Clear();
    }

    private IEnumerator HideClearedBannerLater()
    {
        yield return new WaitForSeconds(4.5f);
        if (waveBannerObj != null && state == EncounterState.Cleared)
            waveBannerObj.SetActive(false);
    }

    private void RefreshWaveHudText()
    {
        if (waveStatusText == null) return;

        if (state == EncounterState.WaveRunning)
        {
            string speciesVi, speciesEn;
            switch (currentWaveIndex)
            {
                case 0: speciesVi = "MẮT BAY";        speciesEn = "FLYING EYE"; break;
                case 1: speciesVi = "YÊU TINH BOM";   speciesEn = "GOBLIN BOMBER"; break;
                case 2: speciesVi = "NẤM ĐỘC";        speciesEn = "MUSHROOM"; break;
                default: speciesVi = "CHIẾN BINH XƯƠNG"; speciesEn = "SKELETON"; break;
            }

            waveStatusText.text = LocalizationManager.T(
                $"ĐỢT {currentWaveIndex + 1}/4: {speciesVi}  -  CÒN {aliveMonsters.Count}/{monstersPerWave}",
                $"WAVE {currentWaveIndex + 1}/4: {speciesEn}  -  LEFT {aliveMonsters.Count}/{monstersPerWave}"
            );
            waveStatusText.color = new Color(0.98f, 0.88f, 0.56f, 1f);
        }
        else if (state == EncounterState.BossFighting)
        {
            waveStatusText.text = LocalizationManager.T(
                "CẢNH BÁO: CỰ THẠCH CƠ GIỚI THỨC TỈNH TẠI TÂM HANG!",
                "WARNING: MECHA-STONE GOLEM AWAKENS AT CENTER!"
            );
            waveStatusText.color = new Color(1f, 0.42f, 0.38f, 1f);
        }
        else if (state == EncounterState.MiniClonesFighting)
        {
            waveStatusText.text = LocalizationManager.T(
                $"GIAI ĐOẠN CUỐI: PHÂN THÂN CỰ THẠCH  -  CÒN {aliveMiniGolems.Count}/10",
                $"FINAL PHASE: MINI GOLEMS  -  LEFT {aliveMiniGolems.Count}/10"
            );
            waveStatusText.color = new Color(0.38f, 0.94f, 1f, 1f);
        }
    }

    private void EnsureWaveHud()
    {
        if (waveHudCanvas != null) return;

        GameObject cGo = new GameObject("CaveWaveHUD_Canvas");
        waveHudCanvas = cGo.AddComponent<Canvas>();
        waveHudCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        waveHudCanvas.sortingOrder = 55;

        var scaler = cGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);

        waveBannerObj = new GameObject("WaveBanner");
        waveBannerObj.transform.SetParent(cGo.transform, false);
        var rt = waveBannerObj.AddComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0.88f);
        rt.anchorMax = new Vector2(0.5f, 0.88f);
        rt.sizeDelta = new Vector2(780f, 54f);
        var bg = waveBannerObj.AddComponent<Image>();
        bg.color = new Color(0.08f, 0.06f, 0.11f, 0.84f);
        bg.raycastTarget = false;

        GameObject txtGo = new GameObject("WaveText");
        txtGo.transform.SetParent(waveBannerObj.transform, false);
        var trt = txtGo.AddComponent<RectTransform>();
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = Vector2.zero;
        trt.offsetMax = Vector2.zero;

        waveStatusText = txtGo.AddComponent<TextMeshProUGUI>();
        waveStatusText.alignment = TextAlignmentOptions.Center;
        waveStatusText.fontSize = 26;
        waveStatusText.fontStyle = FontStyles.Bold;
        waveStatusText.raycastTarget = false;

        waveBannerObj.SetActive(false);
    }
}
