using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Thành phần gắn trên mỗi công trình xây dựng vật lý (Tường Gỗ/Đá, Cửa Gỗ, Giường, Rương).
/// - Tự căn sortingOrder theo chiều sâu Y + BoxCollider2D phủ đủ thân/chân (chống leo lên mặt vật).
/// - Hỗ trợ: Player chặt/phá (hoàn 50%), Quái tấn công đêm Trăng Máu, Sét đánh (nếu không dưới mái),
///   Cửa tự mở riêng cho Player (bằng Physics2D.IgnoreCollision) nhưng vẫn chặn kín quái vật.
/// </summary>
public class SurvivalBuildPiece : MonoBehaviour
{
    public static readonly List<SurvivalBuildPiece> Active = new List<SurvivalBuildPiece>(64);

    public SurvivalBuildPieceType PieceType { get; private set; }
    public Vector2Int Cell { get; private set; }
    public int CurrentMonsterHp { get; private set; }
    public int MaxMonsterHp { get; private set; }
    public bool IsDoorOpen { get; private set; }

    private SpriteRenderer sr;
    private BoxCollider2D boxCol;
    private int playerHitCount = 0;
    private int playerHitsRequired = 3;
    private Vector3 baseWorldPos;
    private Coroutine hurtCo;

    // Cửa tự mở cho Player
    private float doorCheckTimer = 0f;
    private Collider2D[] cachedPlayerCols;
    private Transform cachedPlayerTf;

    private static Material sharedUnlitMat;

    private static readonly Color[] WoodChips =
    {
        new Color(0.62f, 0.40f, 0.20f),
        new Color(0.48f, 0.28f, 0.14f),
        new Color(0.76f, 0.56f, 0.30f)
    };

    private static readonly Color[] StoneChips =
    {
        new Color(0.58f, 0.60f, 0.64f),
        new Color(0.42f, 0.44f, 0.48f),
        new Color(0.76f, 0.78f, 0.80f)
    };

    public static SurvivalBuildPiece Create(SurvivalBuildPieceType type, Vector2Int cell, Vector3 worldCenter, Transform parent, int savedHp = -1)
    {
        var def = SurvivalBuildPieceDatabase.GetDef(type);
        GameObject go = new GameObject($"Build_{type}_{cell.x}_{cell.y}");
        go.transform.SetParent(parent, false);
        go.transform.position = worldCenter;

        var piece = go.AddComponent<SurvivalBuildPiece>();
        piece.Initialize(type, def, cell, worldCenter, savedHp);
        return piece;
    }

    private void Initialize(SurvivalBuildPieceType type, BuildPieceDef def, Vector2Int cell, Vector3 worldCenter, int savedHp)
    {
        PieceType = type;
        Cell = cell;
        baseWorldPos = worldCenter;
        playerHitsRequired = Mathf.Max(1, def.playerHitsToBreak);
        MaxMonsterHp = Mathf.Max(1, def.monsterHp);
        CurrentMonsterHp = (savedHp > 0 && savedHp <= MaxMonsterHp) ? savedHp : MaxMonsterHp;

        if (sharedUnlitMat == null)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
            if (sh != null) sharedUnlitMat = new Material(sh);
        }

        sr = gameObject.AddComponent<SpriteRenderer>();
        sr.sprite = SurvivalBuildPieceDatabase.GetPrimarySprite(type);
        if (sharedUnlitMat != null) sr.material = sharedUnlitMat;
        // Căn sortingOrder theo cạnh đáy ô để đứng đúng chiều sâu top-down 3/4
        sr.sortingOrder = AutoDepthSort.GetSortingOrderForY(worldCenter.y - 0.45f);

        // Chuẩn hóa scale sprite về đúng ô 1m x 1m (dù texture 32px hay kích thước khác)
        if (sr.sprite != null && sr.sprite.bounds.size.x > 0.01f)
        {
            float sx = 1f / sr.sprite.bounds.size.x;
            float sy = 1f / sr.sprite.bounds.size.y;
            float s = (def.isWall || def.isDoor) ? Mathf.Max(sx, sy) : Mathf.Min(sx, sy) * 0.94f;
            transform.localScale = new Vector3(s, s, 1f);
        }

        if (def.blocksMovement)
        {
            boxCol = gameObject.AddComponent<BoxCollider2D>();
            // Phủ đủ thân/chân trong ô 1m để nhân vật không bao giờ leo lên mặt vật
            float invScale = transform.localScale.x > 0.01f ? (1f / transform.localScale.x) : 1f;
            if (def.isWall || def.isDoor)
            {
                // 0.86f giúp khung cửa rộng thoáng (~1.14m) để Player đi qua cực mượt không vướng mép tường!
                boxCol.size = new Vector2(0.86f * invScale, 0.86f * invScale);
                boxCol.offset = Vector2.zero;
            }
            else
            {
                boxCol.size = new Vector2(0.84f * invScale, 0.78f * invScale);
                boxCol.offset = new Vector2(0f, -0.04f * invScale);
            }
        }

        // Gắn behavior chuyên biệt cho Giường và Rương
        if (type == SurvivalBuildPieceType.Bed)
        {
            gameObject.AddComponent<SurvivalBed>().Bind(this);
        }
        else if (type == SurvivalBuildPieceType.Chest)
        {
            gameObject.AddComponent<SurvivalStorageChest>().Bind(this);
        }
    }

    private void OnEnable()
    {
        if (!Active.Contains(this)) Active.Add(this);
    }

    private void OnDisable()
    {
        Active.Remove(this);
    }

    private void Update()
    {
        if (PieceType != SurvivalBuildPieceType.DoorWood || boxCol == null) return;
        // Nếu là mảnh cửa ẩn bên trong khung nhà dựng sẵn (đã có SurvivalInteractiveHouseDoor riêng) -> giữ collider đóng cứng, TUYỆT ĐỐI không tự mở cho Player đi xuyên tường/cửa!
        if (sr != null && sr.color.a < 0.1f) return;

        doorCheckTimer -= Time.deltaTime;
        if (doorCheckTimer > 0f) return;
        doorCheckTimer = 0.12f;

        if (cachedPlayerTf == null)
        {
            GameObject p = GameObject.FindGameObjectWithTag("Player");
            if (p != null)
            {
                cachedPlayerTf = p.transform;
                cachedPlayerCols = p.GetComponentsInChildren<Collider2D>(true);
            }
            else return;
        }

        float distSq = ((Vector2)cachedPlayerTf.position - (Vector2)baseWorldPos).sqrMagnitude;
        bool shouldOpen = distSq <= 2.25f * 2.25f;
        if (shouldOpen != IsDoorOpen)
        {
            IsDoorOpen = shouldOpen;
            if (sr != null)
            {
                sr.sprite = IsDoorOpen
                    ? SurvivalBuildPieceDatabase.GetAltSprite(PieceType)
                    : SurvivalBuildPieceDatabase.GetPrimarySprite(PieceType);
            }
            if (cachedPlayerCols != null)
            {
                for (int i = 0; i < cachedPlayerCols.Length; i++)
                {
                    if (cachedPlayerCols[i] != null)
                        Physics2D.IgnoreCollision(boxCol, cachedPlayerCols[i], IsDoorOpen);
                }
            }
        }
    }

    public void SetVisualAlpha(float alpha)
    {
        if (sr == null) return;
        Color c = sr.color;
        c.a = Mathf.Clamp01(alpha);
        sr.color = c;
    }

    public void UpdateWallVisual(bool hasWallBelow)
    {
        if (PieceType != SurvivalBuildPieceType.WallWood && PieceType != SurvivalBuildPieceType.WallStone)
            return;
        if (sr == null) return;
        sr.sprite = hasWallBelow
            ? SurvivalBuildPieceDatabase.GetAltSprite(PieceType)
            : SurvivalBuildPieceDatabase.GetPrimarySprite(PieceType);
    }

    public void SetChestOpenVisual(bool open)
    {
        if (PieceType != SurvivalBuildPieceType.Chest || sr == null) return;
        sr.sprite = open
            ? SurvivalBuildPieceDatabase.GetAltSprite(PieceType)
            : SurvivalBuildPieceDatabase.GetPrimarySprite(PieceType);
    }

    public void OnHitByPlayer()
    {
        playerHitCount++;
        PlayHurtFeedback();

        if (playerHitCount >= playerHitsRequired)
        {
            BreakPiece(refundMaterials: true);
        }
        else if (playerHitsRequired >= 4)
        {
            DamagePopup.CreateText(baseWorldPos + new Vector3(0f, 0.7f, 0f),
                $"{playerHitCount}/{playerHitsRequired}", new Color(1f, 0.92f, 0.65f));
        }
    }

    public bool IsDamaged => (MaxMonsterHp > 0 && CurrentMonsterHp < MaxMonsterHp) || playerHitCount > 0;
    public float HealthRatio
    {
        get
        {
            float mRatio = MaxMonsterHp > 0 ? Mathf.Clamp01((float)CurrentMonsterHp / MaxMonsterHp) : 1f;
            float pRatio = playerHitsRequired > 0 ? Mathf.Clamp01(1f - (float)playerHitCount / playerHitsRequired) : 1f;
            return Mathf.Min(mRatio, pRatio);
        }
    }

    public void RepairFull()
    {
        CurrentMonsterHp = MaxMonsterHp;
        playerHitCount = 0;
        if (sr != null)
        {
            float a = sr.color.a;
            sr.color = new Color(1f, 1f, 1f, a);
        }
    }

    public void TakeMonsterDamage(int damage)
    {
        if (damage <= 0) return;
        CurrentMonsterHp -= damage;
        PlayHurtFeedback();

        DamagePopup.CreateText(baseWorldPos + new Vector3(0f, 0.65f, 0f),
            $"-{damage}", new Color(1f, 0.42f, 0.35f));

        if (CurrentMonsterHp <= 0)
        {
            BreakPiece(refundMaterials: false);
        }
    }

    public void DestroyByLightning()
    {
        if (SurvivalBuildingGrid.Instance != null && SurvivalBuildingGrid.Instance.IsCellUnderRoof(Cell))
            return;
        BreakPiece(refundMaterials: false);
    }

    public void BreakPiece(bool refundMaterials)
    {
        // Rương vỡ -> rơi toàn bộ đồ bên trong
        var chest = GetComponent<SurvivalStorageChest>();
        if (chest != null)
        {
            chest.DropAllStoredItemsOnBreak();
        }

        // Giường vỡ -> xóa điểm hồi sinh
        if (PieceType == SurvivalBuildPieceType.Bed && SurvivalBuildingGrid.Instance != null)
        {
            SurvivalBuildingGrid.Instance.OnBedDestroyedAt(Cell);
        }

        if (refundMaterials)
        {
            SurvivalBuildPieceDatabase.SpawnRefundLoot(PieceType, baseWorldPos);
        }

        if (SoundManager.Instance != null) SoundManager.Instance.PlayHitImpact();

        if (SurvivalBuildingGrid.Instance != null)
        {
            SurvivalBuildingGrid.Instance.NotifyPieceBroken(Cell, this);
        }
        else
        {
            Destroy(gameObject);
        }

        SurvivalHouseBuilder.Instance?.NotifyHouseCellChanged(Cell, isHit: false, isBroken: true);
    }

    private void PlayHurtFeedback()
    {
        if (SoundManager.Instance != null) SoundManager.Instance.PlayHitImpact();
        if (hurtCo != null) StopCoroutine(hurtCo);
        if (gameObject.activeInHierarchy)
            hurtCo = StartCoroutine(HurtShakeRoutine());

        bool isStone = PieceType == SurvivalBuildPieceType.WallStone || PieceType == SurvivalBuildPieceType.FloorStone;
        SpawnChips(isStone ? StoneChips : WoodChips, 5);

        SurvivalHouseBuilder.Instance?.NotifyHouseCellChanged(Cell, isHit: true, isBroken: false);
    }

    private IEnumerator HurtShakeRoutine()
    {
        float origAlpha = sr != null ? sr.color.a : 1f;
        if (sr != null && origAlpha > 0.01f) sr.color = new Color(1f, 0.82f, 0.72f, origAlpha);
        for (int i = 0; i < 3; i++)
        {
            float dx = (i % 2 == 0 ? 1f : -1f) * 0.06f;
            transform.position = baseWorldPos + new Vector3(dx, 0f, 0f);
            yield return new WaitForSeconds(0.035f);
        }
        transform.position = baseWorldPos;
        if (sr != null) sr.color = new Color(1f, 1f, 1f, origAlpha);
        hurtCo = null;
    }

    private void SpawnChips(Color[] palette, int count)
    {
        for (int i = 0; i < count; i++)
        {
            GameObject chip = new GameObject("BuildChip");
            chip.transform.position = baseWorldPos + new Vector3(Random.Range(-0.22f, 0.22f), Random.Range(-0.10f, 0.25f), 0f);
            var csr = chip.AddComponent<SpriteRenderer>();
            csr.sprite = ProceduralSpriteUtility.GetSoftCircleSprite();
            if (sharedUnlitMat != null) csr.material = sharedUnlitMat;
            csr.color = palette[Random.Range(0, palette.Length)];
            csr.sortingOrder = 16260;
            float sz = Random.Range(0.10f, 0.18f);
            chip.transform.localScale = new Vector3(sz, sz, 1f);
            var rb = chip.AddComponent<Rigidbody2D>();
            rb.gravityScale = 1.6f;
            rb.linearVelocity = new Vector2(Random.Range(-2.2f, 2.2f), Random.Range(1.8f, 3.6f));
            Destroy(chip, 0.42f);
        }
    }
}
