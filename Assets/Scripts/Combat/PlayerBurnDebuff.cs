using UnityEngine;
using System.Collections;

/// <summary>
/// Hiệu ứng THIÊU ĐỐT (Player Burn Debuff) khi trúng Dung nham / Thiên thạch:
/// - Ngọn lửa Pixel-Art bốc cháy trực tiếp trên cơ thể / dưới chân Player.
/// - Hoạt ảnh 6 frame lửa sống động mượt mà, kèm tàn lửa pixel bốc lên.
/// - Luôn bám chặt theo Player trong LateUpdate, triệt tiêu 100% lỗi lệch vị trí hay đốm cam tròn dưới đất.
/// - Gây sát thương theo % máu mỗi nhịp (0.6s) cho đến khi hết thời hạn debuff.
/// </summary>
public class PlayerBurnDebuff : MonoBehaviour
{
    private float remainingDuration = 0f;
    private float tickTimer = 0f;
    private float percentHpPerSec = 0.035f;
    private bool useSingleFootFlame = false;

    private PlayerHealth playerHealth;
    private SpriteRenderer playerSr;
    private Collider2D playerCol;

    private GameObject flameRootObj;
    private SpriteRenderer mainFlameSr;
    private SpriteRenderer leftFlameSr;
    private SpriteRenderer rightFlameSr;
    private UnityEngine.Rendering.Universal.Light2D fireLight;

    private static Sprite[] s_fireFrames;
    private int currentFrame = 0;
    private float animTimer = 0f;
    private float emberTimer = 0f;
    private const float FRAME_DURATION = 0.085f; // ~12 FPS pixel animation

    public static PlayerBurnDebuff Apply(GameObject playerObj, float duration = 3.5f, float percentPerSec = 0.035f, bool singleFootFlame = false)
    {
        if (playerObj == null) return null;
        var pHealth = playerObj.GetComponent<PlayerHealth>() ?? playerObj.GetComponentInParent<PlayerHealth>();
        if (pHealth == null || pHealth.IsDead) return null;

        var debuff = pHealth.GetComponent<PlayerBurnDebuff>();
        bool isNew = (debuff == null);
        if (isNew)
        {
            debuff = pHealth.gameObject.AddComponent<PlayerBurnDebuff>();
        }

        debuff.useSingleFootFlame = singleFootFlame;
        debuff.InitOrRefresh(duration, percentPerSec, isNew);
        return debuff;
    }

    private void InitOrRefresh(float duration, float percent, bool isNew)
    {
        remainingDuration = Mathf.Max(remainingDuration, duration);
        percentHpPerSec = Mathf.Max(percentHpPerSec, percent);

        if (isNew)
        {
            playerHealth = GetComponent<PlayerHealth>();
            playerSr = GetComponent<SpriteRenderer>() ?? GetComponentInChildren<SpriteRenderer>();
            playerCol = GetComponent<Collider2D>() ?? GetComponentInChildren<Collider2D>();

            CreateOnBodyPixelFlames();
            DamagePopup.CreateText(transform.position + Vector3.up * 1.2f, LocalizationManager.T("THIÊU ĐỐT!", "BURNING!"), new Color(1.0f, 0.45f, 0.1f));
        }
        else
        {
            if (flameRootObj == null)
            {
                CreateOnBodyPixelFlames();
            }
        }
    }

    private void CreateOnBodyPixelFlames()
    {
        if (flameRootObj != null) Destroy(flameRootObj);

        s_fireFrames = EnemyBurnEffect.GetPixelFireFrames();

        flameRootObj = new GameObject("PlayerBurnFlame_VFX");
        flameRootObj.transform.SetParent(null, false);

        float desiredHeight = useSingleFootFlame ? 0.20f : 0.38f;
        float desiredWidth  = useSingleFootFlame ? 0.24f : 0.34f;
        flameRootObj.transform.localScale = new Vector3(desiredWidth, desiredHeight, 1f);

        UpdateFlameWorldPosition();

        int baseSort = (playerSr != null) ? playerSr.sortingOrder + 2 : 5100;
        int sortLayerId = (playerSr != null) ? playerSr.sortingLayerID : 0;
        float footSpreadX = 0.38f;

        // 1. Ngọn lửa trung tâm (riêng chế độ Sinh Tồn chỉ giữ đúng 1 ngọn gọn dưới chân!)
        GameObject mainObj = new GameObject("PixelFlame_Main");
        mainObj.transform.SetParent(flameRootObj.transform, false);
        mainObj.transform.localPosition = Vector3.zero;
        mainObj.transform.localScale = Vector3.one * (useSingleFootFlame ? 0.90f : 0.95f);
        mainFlameSr = mainObj.AddComponent<SpriteRenderer>();
        if (s_fireFrames != null && s_fireFrames.Length > 0) mainFlameSr.sprite = s_fireFrames[0];
        mainFlameSr.sortingLayerID = sortLayerId;
        mainFlameSr.sortingOrder = baseSort + 1;
        mainFlameSr.color = new Color(1f, 1f, 1f, 0.90f);

        leftFlameSr = null;
        rightFlameSr = null;
        if (!useSingleFootFlame)
        {
            // 2. Ngọn lửa nhỏ chân trái
            GameObject leftObj = new GameObject("PixelFlame_Left");
            leftObj.transform.SetParent(flameRootObj.transform, false);
            leftObj.transform.localPosition = new Vector3(-footSpreadX, 0.02f, 0f);
            leftObj.transform.localRotation = Quaternion.Euler(0f, 0f, 7f);
            leftObj.transform.localScale = Vector3.one * 0.68f;
            leftFlameSr = leftObj.AddComponent<SpriteRenderer>();
            if (s_fireFrames != null && s_fireFrames.Length > 2) leftFlameSr.sprite = s_fireFrames[2];
            leftFlameSr.sortingLayerID = sortLayerId;
            leftFlameSr.sortingOrder = baseSort;
            leftFlameSr.color = new Color(1f, 0.92f, 0.82f, 0.82f);

            // 3. Ngọn lửa nhỏ chân phải
            GameObject rightObj = new GameObject("PixelFlame_Right");
            rightObj.transform.SetParent(flameRootObj.transform, false);
            rightObj.transform.localPosition = new Vector3(footSpreadX, 0.02f, 0f);
            rightObj.transform.localRotation = Quaternion.Euler(0f, 0f, -7f);
            rightObj.transform.localScale = Vector3.one * 0.68f;
            rightFlameSr = rightObj.AddComponent<SpriteRenderer>();
            if (s_fireFrames != null && s_fireFrames.Length > 4) rightFlameSr.sprite = s_fireFrames[4];
            rightFlameSr.flipX = true;
            rightFlameSr.sortingLayerID = sortLayerId;
            rightFlameSr.sortingOrder = baseSort;
            rightFlameSr.color = new Color(1f, 0.92f, 0.82f, 0.82f);
        }

        // 4. Ánh sáng lửa ấm dịu
        fireLight = flameRootObj.AddComponent<UnityEngine.Rendering.Universal.Light2D>();
        if (fireLight != null)
        {
            fireLight.lightType = UnityEngine.Rendering.Universal.Light2D.LightType.Point;
            fireLight.color = new Color(1.0f, 0.45f, 0.10f);
            fireLight.intensity = 0.5f;
            fireLight.pointLightInnerRadius = 0.15f;
            fireLight.pointLightOuterRadius = 0.95f;
        }
    }

    void Update()
    {
        if (playerHealth == null || playerHealth.IsDead)
        {
            Cleanup();
            return;
        }

        float dt = Time.deltaTime;
        remainingDuration -= dt;
        tickTimer -= dt;
        animTimer += dt;
        emberTimer += dt;

        // Chạy hoạt ảnh ngọn lửa pixel 6 frame
        if (animTimer >= FRAME_DURATION && s_fireFrames != null && s_fireFrames.Length > 0)
        {
            animTimer -= FRAME_DURATION;
            currentFrame = (currentFrame + 1) % s_fireFrames.Length;

            if (mainFlameSr != null) mainFlameSr.sprite = s_fireFrames[currentFrame];
            if (leftFlameSr != null) leftFlameSr.sprite = s_fireFrames[(currentFrame + 2) % s_fireFrames.Length];
            if (rightFlameSr != null) rightFlameSr.sprite = s_fireFrames[(currentFrame + 4) % s_fireFrames.Length];
        }

        // Đồng bộ sortingOrder
        if (playerSr != null && mainFlameSr != null)
        {
            int baseSort = playerSr.sortingOrder + 2;
            mainFlameSr.sortingOrder = baseSort + 1;
            if (leftFlameSr != null) leftFlameSr.sortingOrder = baseSort;
            if (rightFlameSr != null) rightFlameSr.sortingOrder = baseSort;
        }

        // Tàn lửa bay lên
        if (emberTimer >= 0.28f && remainingDuration > 0.2f)
        {
            emberTimer = 0f;
            SpawnPixelEmber();
        }

        // Sát thương theo nhịp
        if (tickTimer <= 0f)
        {
            tickTimer = 0.6f;
            int tickDmg = Mathf.Max(1, Mathf.RoundToInt(playerHealth.MaxHealth * percentHpPerSec * 0.6f));
            playerHealth.TakeDamage(tickDmg);
            DamagePopup.CreateText(transform.position + Vector3.up * 0.7f, $"-{tickDmg}", new Color(1.0f, 0.42f, 0.12f));
        }

        if (remainingDuration <= 0f)
        {
            Cleanup();
        }
    }

    void LateUpdate()
    {
        UpdateFlameWorldPosition();
    }

    private void UpdateFlameWorldPosition()
    {
        if (flameRootObj == null) return;

        if (playerCol == null) playerCol = GetComponent<Collider2D>() ?? GetComponentInChildren<Collider2D>();
        if (playerSr == null) playerSr = GetComponent<SpriteRenderer>() ?? GetComponentInChildren<SpriteRenderer>();

        Vector3 targetPos = transform.position;
        if (useSingleFootFlame)
        {
            // Chế độ Sinh Tồn: Neo chuẩn 100% tại đế giày đo từ sprite idle_down.png (96x80, BottomCenter, bbox B=58 -> min.y + 27.5% height = pos.y + 0.6875m)
            float shoeY = (playerSr != null && playerSr.bounds.size.y > 0.1f)
                ? (playerSr.bounds.min.y + playerSr.bounds.size.y * 0.275f)
                : (transform.position.y + 0.6875f);
            float centerX = (playerSr != null && playerSr.bounds.size.x > 0.1f) ? playerSr.bounds.center.x : transform.position.x;
            targetPos = new Vector3(centerX, shoeY, transform.position.z - 0.04f);
        }
        else if (playerCol != null && playerCol.enabled && playerCol.bounds.size.sqrMagnitude > 0.001f)
        {
            Bounds b = playerCol.bounds;
            targetPos = new Vector3(b.center.x, b.min.y + b.size.y * 0.06f, transform.position.z - 0.04f);
        }
        else if (playerSr != null && playerSr.bounds.size.sqrMagnitude > 0.001f)
        {
            Bounds b = playerSr.bounds;
            targetPos = new Vector3(b.center.x, b.min.y + b.size.y * 0.06f, transform.position.z - 0.04f);
        }
        else
        {
            targetPos = transform.position + Vector3.down * 0.25f;
            targetPos.z = transform.position.z - 0.04f;
        }

        flameRootObj.transform.position = targetPos;
    }

    private void SpawnPixelEmber()
    {
        if (flameRootObj == null) return;
        GameObject ember = new GameObject("PlayerPixelFireEmber");
        ember.transform.position = flameRootObj.transform.position + new Vector3(Random.Range(-0.16f, 0.16f), Random.Range(0.02f, 0.14f), -0.06f);
        ember.transform.localScale = Vector3.one * Random.Range(0.06f, 0.10f);

        var sr = ember.AddComponent<SpriteRenderer>();
        sr.sprite = EnemyBurnEffect.GetPixelSquareSprite();
        sr.color = Random.value > 0.4f
            ? new Color(1.0f, 0.85f, 0.22f, 0.90f)
            : new Color(1.0f, 0.35f, 0.08f, 0.90f);
        sr.sortingOrder = (mainFlameSr != null) ? mainFlameSr.sortingOrder + 2 : 5200;

        ember.AddComponent<RisingPixelEmberMover>();
    }

    private void Cleanup()
    {
        if (flameRootObj != null)
        {
            Destroy(flameRootObj);
            flameRootObj = null;
        }
        Destroy(this);
    }

    void OnDestroy()
    {
        if (flameRootObj != null)
        {
            Destroy(flameRootObj);
            flameRootObj = null;
        }
    }
}
