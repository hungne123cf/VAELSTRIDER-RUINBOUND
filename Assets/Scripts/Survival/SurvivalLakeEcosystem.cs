using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Hệ Sinh Thái Bóng Cá Bí Ẩn Dưới Hồ (Chuẩn Play Together)
/// - Dưới mặt nước CHỈ hiện BÓNG ĐEN-XANH MỜ (Silhouette) chia 4 cỡ bóng (Nhỏ S / Vừa M / Lớn L / Khổng Lồ XL).
/// - Chỉ khi Player giật cần kéo lên khỏi mặt nước mới lộ nguyên hình & màu sắc thật của loài thủy sản!
/// - Hỗ trợ tương tác trực tiếp với phao câu: bóng cá gần phao nhất sẽ quay đầu bơi tới ngửi phao, rỉa mồi (nhử),
///   hoảng sợ biến mất nếu Player chạy ầm ầm xuống nước hoặc giật quá sớm!
/// - Tối ưu 60 FPS Android: 1 Texture + 1 Unlit Material dùng chung, tự ngủ đông 0% CPU khi xa hồ > 28m.
/// </summary>
public class SurvivalLakeEcosystem : MonoBehaviour
{
    public enum AquaticSpecies
    {
        Salmon = 0,      // Row 0, Col 0 -> Medium (Phi Lê Cá)
        Clownfish = 1,   // Row 0, Col 1 -> Small  (Phi Lê Cá)
        Flounder = 2,    // Row 0, Col 2 -> Medium (Phi Lê Cá)
        Octopus = 3,     // Row 0, Col 3 -> Large  (Xúc Tu)
        Sunfish = 4,     // Row 1, Col 0 -> Medium (Phi Lê Cá)
        Betta = 5,       // Row 1, Col 1 -> Medium (Phi Lê Cá)
        Snail = 6,       // Row 1, Col 2 -> Small  (Thịt Sò Ốc)
        Axolotl = 7,     // Row 1, Col 3 -> Giant  (Mỹ Vị Hồ)
        ShadowFish = 8,  // Row 2, Col 0 -> Large  (Phi Lê Cá x2)
        GoldCarp = 9,    // Row 2, Col 1 -> Large  (Phi Lê Cá x2)
        Clam = 12,       // Row 3, Col 0 -> Small  (Thịt Sò Ốc)
        Starfish = 14    // Row 3, Col 2 -> Giant  (Mỹ Vị Hồ)
    }

    public enum ShadowSize
    {
        Small = 0,   // S
        Medium = 1,  // M
        Large = 2,   // L
        Giant = 3    // XL (Hiếm)
    }

    public class FishShadowHandle
    {
        internal SurvivalLakeEcosystem owner;
        internal FishAgent agent;

        public bool IsValid => owner != null && agent != null && agent.go != null && !agent.isHidden;
        public int SpeciesIdx => agent != null ? agent.speciesIdx : 0;
        public ShadowSize Size => agent != null ? agent.shadowSize : ShadowSize.Medium;
        public bool HasReachedBobber => IsValid && (agent.pos - agent.bobberTarget).sqrMagnitude <= 0.42f * 0.42f;

        public void TriggerNibbleLunge()
        {
            if (!IsValid) return;
            agent.nibbleLungeTimer = 0.22f;
        }

        public void ScareAway()
        {
            if (owner == null || agent == null) return;
            owner.ScareAgent(agent);
            agent = null;
        }

        public void ConsumeCaught()
        {
            if (owner == null || agent == null) return;
            owner.HideAgentForRespawn(agent, Random.Range(9f, 15f));
            agent = null;
        }

        public void Release()
        {
            if (agent != null)
            {
                agent.attractedToBobber = false;
                agent.nibbleLungeTimer = 0f;
            }
            agent = null;
        }
    }

    private const int FRAMES_PER_SPECIES = 11;
    private const int CELL_PX = 16;

    private static readonly List<SurvivalLakeEcosystem> activeEcosystems = new List<SurvivalLakeEcosystem>();
    private static Sprite[][] speciesFrames; // [16][11]
    private static Material sharedFishMat;
    private static bool spritesReady = false;

    private static readonly Color ShadowNormalColor = new Color(0.03f, 0.09f, 0.13f, 0.54f);
    private static readonly Color ShadowGiantColorA = new Color(0.05f, 0.14f, 0.18f, 0.64f);
    private static readonly Color ShadowGiantColorB = new Color(0.14f, 0.24f, 0.22f, 0.72f);

    internal class FishAgent
    {
        public AquaticSpecies species;
        public int speciesIdx;
        public ShadowSize shadowSize;
        public bool isBottomDweller;
        public GameObject go;
        public SpriteRenderer sr;
        public Vector2 pos;
        public Vector2 dir;
        public float speed;
        public float baseSpeed;
        public float turnTimer;
        public float fleeTimer;
        public float animTimer;
        public int animFrame;

        // Tương tác câu cá kiểu Play Together
        public bool attractedToBobber;
        public Vector2 bobberTarget;
        public float nibbleLungeTimer;
        public bool isHidden;
        public float respawnTimer;
    }

    private InteractivePixelWater2D parentLake;
    private Vector2 lakeMin;
    private Vector2 lakeSize;
    private readonly List<FishAgent> fishes = new List<FishAgent>(12);
    private Transform cachedPlayer;

    public static SurvivalLakeEcosystem AttachToLake(InteractivePixelWater2D lake, Vector2 worldMin, Vector2 worldSize, int fishSortingOrder)
    {
        if (lake == null) return null;
        var eco = lake.gameObject.GetComponent<SurvivalLakeEcosystem>();
        if (eco == null) eco = lake.gameObject.AddComponent<SurvivalLakeEcosystem>();
        eco.Initialize(lake, worldMin, worldSize, fishSortingOrder);
        return eco;
    }

    private static void EnsureSpritesReady()
    {
        if (spritesReady) return;
        spritesReady = true;

        Texture2D tex = Resources.Load<Texture2D>("Survival/Aquatic/fish_anim_sheet");
        if (tex == null) return;

        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;

        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
        if (sh != null) sharedFishMat = new Material(sh);

        speciesFrames = new Sprite[16][];
        int texH = tex.height;
        int totalFrames = Mathf.Max(1, tex.width / 64);

        for (int row = 0; row < 4; row++)
        {
            for (int col = 0; col < 4; col++)
            {
                int spIdx = row * 4 + col;
                speciesFrames[spIdx] = new Sprite[totalFrames];
                int py = texH - (row + 1) * CELL_PX;
                for (int f = 0; f < totalFrames; f++)
                {
                    int px = f * 64 + col * CELL_PX;
                    if (px + CELL_PX <= tex.width && py >= 0)
                    {
                        speciesFrames[spIdx][f] = Sprite.Create(tex, new Rect(px, py, CELL_PX, CELL_PX), new Vector2(0.5f, 0.5f), 16f);
                    }
                }
            }
        }
    }

    public static Sprite[] GetSpeciesFrames(int speciesIndex)
    {
        EnsureSpritesReady();
        if (speciesFrames == null || speciesIndex < 0 || speciesIndex >= speciesFrames.Length) return null;
        return speciesFrames[speciesIndex];
    }

    public static ShadowSize GetShadowSizeForSpecies(AquaticSpecies sp)
    {
        switch (sp)
        {
            case AquaticSpecies.Snail:
            case AquaticSpecies.Clam:
            case AquaticSpecies.Clownfish:
                return ShadowSize.Small;

            case AquaticSpecies.Octopus:
            case AquaticSpecies.ShadowFish:
            case AquaticSpecies.GoldCarp:
                return ShadowSize.Large;

            case AquaticSpecies.Axolotl:
            case AquaticSpecies.Starfish:
                return ShadowSize.Giant;

            default:
                return ShadowSize.Medium;
        }
    }

    private static float GetScaleForShadowSize(ShadowSize sz)
    {
        switch (sz)
        {
            case ShadowSize.Small:  return 0.72f;
            case ShadowSize.Large:  return 1.30f;
            case ShadowSize.Giant:  return 1.62f;
            default:                return 0.98f;
        }
    }

    /// <summary>
    /// Tìm bóng cá gần phao câu nhất trong hồ và kéo nó quay đầu bơi lại ngửi phao (chuẩn Play Together)!
    /// Nếu ném Hoàn Hảo (bonusRare = true), ưu tiên chọn bóng Lớn / Khổng Lồ trong tầm quét.
    /// </summary>
    public static FishShadowHandle AttractNearestShadowToBobber(Vector2 bobberPos, bool bonusRare = false, float maxSearchRadius = 9.0f)
    {
        SurvivalLakeEcosystem bestEco = null;
        FishAgent bestAgent = null;
        float bestScore = float.MaxValue;
        float maxR2 = maxSearchRadius * maxSearchRadius;

        for (int e = 0; e < activeEcosystems.Count; e++)
        {
            var eco = activeEcosystems[e];
            if (eco == null) continue;
            for (int i = 0; i < eco.fishes.Count; i++)
            {
                var f = eco.fishes[i];
                if (f == null || f.go == null || f.isHidden || f.attractedToBobber) continue;
                float d2 = (f.pos - bobberPos).sqrMagnitude;
                if (d2 > maxR2) continue;

                // Ném Hoàn Hảo ưu tiên hút bóng Lớn/Khổng Lồ mạnh hơn!
                float score = Mathf.Sqrt(d2);
                if (bonusRare && (f.shadowSize == ShadowSize.Giant || f.shadowSize == ShadowSize.Large))
                    score *= 0.45f;

                if (score < bestScore)
                {
                    bestScore = score;
                    bestEco = eco;
                    bestAgent = f;
                }
            }
        }

        if (bestEco != null && bestAgent != null)
        {
            bestAgent.attractedToBobber = true;
            bestAgent.bobberTarget = bobberPos;
            bestAgent.fleeTimer = 0f;
            bestAgent.nibbleLungeTimer = 0f;
            return new FishShadowHandle { owner = bestEco, agent = bestAgent };
        }
        return null;
    }

    private void Initialize(InteractivePixelWater2D lake, Vector2 min, Vector2 size, int fishSortingOrder)
    {
        EnsureSpritesReady();
        if (speciesFrames == null) return;

        if (!activeEcosystems.Contains(this)) activeEcosystems.Add(this);

        parentLake = lake;
        lakeMin = min;
        lakeSize = size;

        for (int i = 0; i < fishes.Count; i++)
        {
            if (fishes[i].go != null) Destroy(fishes[i].go);
        }
        fishes.Clear();

        float area = size.x * size.y;
        int totalCount = Mathf.Clamp(Mathf.RoundToInt(area / 36f), 6, 10);

        for (int i = 0; i < totalCount; i++)
        {
            AquaticSpecies sp = RollRandomSpecies();
            SpawnFishAgent(sp, fishSortingOrder);
        }
    }

    private static AquaticSpecies RollRandomSpecies()
    {
        float r = Random.value;
        if (r < 0.12f)
        {
            // 12% Bóng Khổng Lồ XL (Hiếm): Kỳ Nhông Hồng / Sao Biển
            return Random.value < 0.55f ? AquaticSpecies.Axolotl : AquaticSpecies.Starfish;
        }
        if (r < 0.34f)
        {
            // 22% Bóng Lớn L: Bạch Tuộc / Cá Đen / Cá Chép Vàng
            int pick = Random.Range(0, 3);
            return pick == 0 ? AquaticSpecies.Octopus : (pick == 1 ? AquaticSpecies.ShadowFish : AquaticSpecies.GoldCarp);
        }
        if (r < 0.68f)
        {
            // 34% Bóng Vừa M: Cá Hồi / Cá Bơn / Cá Rô / Cá Xiêm
            AquaticSpecies[] med = { AquaticSpecies.Salmon, AquaticSpecies.Flounder, AquaticSpecies.Sunfish, AquaticSpecies.Betta };
            return med[Random.Range(0, med.Length)];
        }
        // 32% Bóng Nhỏ S: Ốc / Sò / Cá Hề
        AquaticSpecies[] sml = { AquaticSpecies.Snail, AquaticSpecies.Clam, AquaticSpecies.Clownfish };
        return sml[Random.Range(0, sml.Length)];
    }

    private void SpawnFishAgent(AquaticSpecies species, int sortOrder)
    {
        int spIdx = (int)species;
        if (speciesFrames[spIdx] == null || speciesFrames[spIdx].Length == 0) return;

        bool bottomDweller = (species == AquaticSpecies.Snail || species == AquaticSpecies.Clam || species == AquaticSpecies.Starfish);
        ShadowSize sz = GetShadowSizeForSpecies(species);
        Vector2 spawnPos = FindRandomDeepPoint();

        GameObject go = new GameObject("LakeShadow_" + sz);
        go.transform.position = new Vector3(spawnPos.x, spawnPos.y, 0f);
        go.transform.localScale = Vector3.one * GetScaleForShadowSize(sz);

        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = speciesFrames[spIdx][0];
        if (sharedFishMat != null) sr.material = sharedFishMat;
        sr.sortingOrder = sortOrder;
        // Chuẩn Play Together: Chỉ hiện bóng tối mờ dưới nước, giật lên mới lộ màu thật!
        sr.color = sz == ShadowSize.Giant ? ShadowGiantColorA : ShadowNormalColor;

        float spd = bottomDweller ? Random.Range(0.22f, 0.36f) : Random.Range(0.75f, 1.30f);
        float angle = Random.Range(0f, Mathf.PI * 2f);

        fishes.Add(new FishAgent
        {
            species = species,
            speciesIdx = spIdx,
            shadowSize = sz,
            isBottomDweller = bottomDweller,
            go = go,
            sr = sr,
            pos = spawnPos,
            dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)),
            speed = spd,
            baseSpeed = spd,
            turnTimer = Random.Range(1.5f, 4.0f),
            animFrame = Random.Range(0, FRAMES_PER_SPECIES)
        });
    }

    private Vector2 FindRandomDeepPoint()
    {
        Vector2 spawnPos = lakeMin + lakeSize * 0.5f;
        for (int attempt = 0; attempt < 24; attempt++)
        {
            Vector2 cand = new Vector2(
                lakeMin.x + Random.Range(1.4f, Mathf.Max(1.5f, lakeSize.x - 1.4f)),
                lakeMin.y + Random.Range(1.4f, Mathf.Max(1.5f, lakeSize.y - 1.4f))
            );
            if (parentLake != null && parentLake.IsPointInDeepWater(cand))
            {
                return cand;
            }
        }
        return spawnPos;
    }

    internal void ScareAgent(FishAgent f)
    {
        if (f == null) return;
        f.attractedToBobber = false;
        f.nibbleLungeTimer = 0f;
        InteractivePixelWater2D.CreateWorldSplash(f.pos, 1.8f, 2);
        HideAgentForRespawn(f, Random.Range(7f, 12f));
    }

    internal void HideAgentForRespawn(FishAgent f, float delay)
    {
        if (f == null) return;
        f.attractedToBobber = false;
        f.nibbleLungeTimer = 0f;
        f.isHidden = true;
        f.respawnTimer = delay;
        if (f.go != null) f.go.SetActive(false);
    }

    private void RespawnAgent(FishAgent f)
    {
        AquaticSpecies sp = RollRandomSpecies();
        int spIdx = (int)sp;
        f.species = sp;
        f.speciesIdx = spIdx;
        f.shadowSize = GetShadowSizeForSpecies(sp);
        f.isBottomDweller = (sp == AquaticSpecies.Snail || sp == AquaticSpecies.Clam || sp == AquaticSpecies.Starfish);
        f.pos = FindRandomDeepPoint();
        f.baseSpeed = f.isBottomDweller ? Random.Range(0.22f, 0.36f) : Random.Range(0.75f, 1.30f);
        f.speed = f.baseSpeed;
        f.isHidden = false;
        f.attractedToBobber = false;
        f.fleeTimer = 0f;

        if (f.go != null)
        {
            f.go.transform.position = new Vector3(f.pos.x, f.pos.y, 0f);
            f.go.transform.localScale = Vector3.one * GetScaleForShadowSize(f.shadowSize);
            f.go.SetActive(true);
        }
        if (f.sr != null)
        {
            f.sr.color = f.shadowSize == ShadowSize.Giant ? ShadowGiantColorA : ShadowNormalColor;
        }
    }

    void OnDestroy()
    {
        activeEcosystems.Remove(this);
        for (int i = 0; i < fishes.Count; i++)
        {
            if (fishes[i].go != null) Destroy(fishes[i].go);
        }
        fishes.Clear();
    }

    void Update()
    {
        if (fishes.Count == 0 || parentLake == null || Time.timeScale <= 0.001f) return;

        if (cachedPlayer == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null) cachedPlayer = p.transform;
        }

        Vector2 playerPos = cachedPlayer != null ? (Vector2)cachedPlayer.position : new Vector2(99999f, 99999f);
        if (cachedPlayer != null)
        {
            float dx = Mathf.Max(0f, Mathf.Max(lakeMin.x - playerPos.x, playerPos.x - (lakeMin.x + lakeSize.x)));
            float dy = Mathf.Max(0f, Mathf.Max(lakeMin.y - playerPos.y, playerPos.y - (lakeMin.y + lakeSize.y)));
            float lakeWake = SurvivalPerformanceProfile.LakeWakeDistance;
        if (dx * dx + dy * dy > lakeWake * lakeWake) return;
        }

        bool playerInWater = cachedPlayer != null && InteractivePixelWater2D.IsAnyPointInWater(playerPos, 0.06f);
        float dt = Time.deltaTime;
        float now = Time.time;

        for (int i = 0; i < fishes.Count; i++)
        {
            var f = fishes[i];
            if (f.go == null) continue;

            // Đợi hồi sinh bóng cá mới
            if (f.isHidden)
            {
                f.respawnTimer -= dt;
                if (f.respawnTimer <= 0f) RespawnAgent(f);
                continue;
            }

            // Bóng Khổng Lồ (XL) ánh gợn nhẹ bí ẩn để người chơi dễ phấn khích phát hiện
            if (f.shadowSize == ShadowSize.Giant && f.sr != null)
            {
                float glow = 0.5f + 0.5f * Mathf.Sin(now * 3.2f + i);
                f.sr.color = Color.Lerp(ShadowGiantColorA, ShadowGiantColorB, glow);
            }

            // Chế độ 1: Đang bị thu hút bơi tới phao câu (Play Together!)
            if (f.attractedToBobber)
            {
                Vector2 toBobber = f.bobberTarget - f.pos;
                float dist = toBobber.magnitude;
                if (dist > 0.02f) f.dir = toBobber / dist;

                if (f.nibbleLungeTimer > 0f)
                {
                    // Rỉa nhẹ vào phao rồi lùi khẽ 1 nhịp
                    f.nibbleLungeTimer -= dt;
                    float lunge = Mathf.Sin((f.nibbleLungeTimer / 0.22f) * Mathf.PI) * 0.24f;
                    Vector2 pokePos = f.bobberTarget - f.dir * (0.32f - lunge);
                    f.go.transform.position = new Vector3(pokePos.x, pokePos.y, 0f);
                }
                else if (dist > 0.36f)
                {
                    float approachSpd = Mathf.Max(1.35f, f.baseSpeed * 1.45f);
                    f.pos += f.dir * Mathf.Min(dist - 0.34f, approachSpd * dt);
                    f.go.transform.position = new Vector3(f.pos.x, f.pos.y, 0f);
                }
                else
                {
                    f.go.transform.position = new Vector3(f.pos.x, f.pos.y, 0f);
                }

                f.sr.flipX = f.dir.x > 0f;
                StepAnimation(f, dt, 10f);
                continue;
            }

            // Chế độ 2: Nếu Player lội thẳng xuống nước sát bóng cá -> hoảng sợ biến mất (chuẩn Play Together!)
            if (playerInWater)
            {
                float dSq = (f.pos - playerPos).sqrMagnitude;
                if (dSq < 2.2f * 2.2f)
                {
                    ScareAgent(f);
                    continue;
                }
            }

            // Chế độ 3: Bơi tuần tra tự nhiên dưới lòng hồ
            if (f.fleeTimer > 0f)
            {
                f.fleeTimer -= dt;
                f.speed = f.baseSpeed * 2.2f;
            }
            else
            {
                f.speed = Mathf.Lerp(f.speed, f.baseSpeed, dt * 3f);
                f.turnTimer -= dt;
                if (f.turnTimer <= 0f)
                {
                    f.turnTimer = f.isBottomDweller ? Random.Range(3f, 6f) : Random.Range(1.6f, 3.8f);
                    float turnAngle = Random.Range(-1.1f, 1.1f);
                    float cos = Mathf.Cos(turnAngle);
                    float sin = Mathf.Sin(turnAngle);
                    f.dir = new Vector2(f.dir.x * cos - f.dir.y * sin, f.dir.x * sin + f.dir.y * cos).normalized;
                }
            }

            Vector2 nextPos = f.pos + f.dir * (f.speed * dt);
            if (!parentLake.IsPointInDeepWater(nextPos))
            {
                Vector2 toCenter = (lakeMin + lakeSize * 0.5f - f.pos).normalized;
                f.dir = (toCenter + Random.insideUnitCircle * 0.45f).normalized;
                nextPos = f.pos + f.dir * (f.speed * dt);
                if (!parentLake.IsPointInDeepWater(nextPos)) nextPos = f.pos;
            }

            f.pos = nextPos;
            f.go.transform.position = new Vector3(f.pos.x, f.pos.y, 0f);
            f.sr.flipX = f.dir.x > 0f;

            float fps = f.isBottomDweller ? 4.5f : (f.fleeTimer > 0f ? 14f : 8.0f);
            StepAnimation(f, dt, fps);
        }
    }

    private void StepAnimation(FishAgent f, float dt, float fps)
    {
        f.animTimer += dt;
        if (f.animTimer >= 1f / fps)
        {
            f.animTimer = 0f;
            Sprite[] frames = speciesFrames[f.speciesIdx];
            f.animFrame = (f.animFrame + 1) % frames.Length;
            f.sr.sprite = frames[f.animFrame];
        }
    }
}
