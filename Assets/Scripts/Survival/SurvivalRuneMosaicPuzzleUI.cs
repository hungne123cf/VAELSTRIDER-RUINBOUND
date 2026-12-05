using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// VAELSTRIDER: RUINBOUND - Minigame Đài Cổ Ngữ Phong Ấn (Aethel Rune Tablet Puzzle)
/// - Giao diện độc quyền Dark Fantasy: Phiến đá bazan đinh đồng, bảng luật da cổ tối,
///   ô đá khắc cổ ngữ phát sáng & icon Tinh Thể Sao Xanh (item_star.png) của riêng VAELSTRIDER.
/// - Không cho vẽ đè lên ô đã khắc; có nút QUAY LẠI (Undo từng bước), GỢI Ý (Hint) & ĐÓNG.
/// - Sinh đề ngẫu nhiên 100% có đáp án khớp khít mỗi lần qua cửa (Cửa Vào 4x4 dễ, Cửa Ra 5x5 khó hơn).
/// </summary>
public class SurvivalRuneMosaicPuzzleUI : MonoBehaviour
{
    public static SurvivalRuneMosaicPuzzleUI Instance { get; private set; }
    public static bool IsOpen => Instance != null && Instance.rootPanel != null && Instance.rootPanel.activeSelf;

    private struct SolutionRect
    {
        public int x0, y0, x1, y1;
        public int numX, numY, area;
        public bool hasStar;
        public int starX, starY;

        public SolutionRect(int x0, int y0, int x1, int y1, int numX, int numY, bool hasStar = false, int starX = -1, int starY = -1)
        {
            this.x0 = x0; this.y0 = y0; this.x1 = x1; this.y1 = y1;
            this.numX = numX; this.numY = numY;
            this.area = (x1 - x0 + 1) * (y1 - y0 + 1);
            this.hasStar = hasStar; this.starX = starX; this.starY = starY;
        }
    }

    private class PuzzlePreset
    {
        public int cols, rows;
        public bool requireOneStar;
        public string titleVi, titleEn;
        public string cardNameVi, cardNameEn;
        public string ruleVi, ruleEn;
        public List<SolutionRect> solutions = new List<SolutionRect>();
    }

    private class PlacedPiece
    {
        public int id;
        public int x0, y0, x1, y1;
        public int colorIndex;
        public bool isValid;

        public PlacedPiece Clone() => new PlacedPiece
        {
            id = id, x0 = x0, y0 = y0, x1 = x1, y1 = y1,
            colorIndex = colorIndex, isValid = isValid
        };
    }

    // Bảng màu Năng Lượng Cổ Ngữ Aethel (trầm sâu, phát sáng kiểu Dark Fantasy, khác hẳn kính biển pastel)
    private static readonly Color[] RuneEnergyPalette =
    {
        new Color(0.24f, 0.70f, 0.78f, 0.96f), // Lam Aethel
        new Color(0.82f, 0.58f, 0.22f, 0.96f), // Vàng Đồng Cổ
        new Color(0.56f, 0.34f, 0.76f, 0.96f), // Tím Hư Không
        new Color(0.24f, 0.64f, 0.44f, 0.96f), // Ngọc Rừng Sâu
        new Color(0.76f, 0.30f, 0.32f, 0.96f), // Đỏ Huyết Thạch
        new Color(0.32f, 0.50f, 0.82f, 0.96f), // Xanh Tinh Tú
        new Color(0.74f, 0.44f, 0.24f, 0.96f), // Hổ Phách Lửa
        new Color(0.42f, 0.66f, 0.30f, 0.96f)  // Lục Cổ Ngữ
    };

    private static readonly Color EmptyTint          = new Color(0.92f, 0.90f, 0.98f, 1.00f);
    private static readonly Color DragPreviewValid   = new Color(0.98f, 0.84f, 0.40f, 0.86f);
    private static readonly Color DragPreviewBlocked = new Color(0.88f, 0.22f, 0.24f, 0.88f);
    private static readonly Color InvalidTintColor   = new Color(0.86f, 0.20f, 0.22f, 0.96f);
    private static readonly Color VictoryGlowColor   = new Color(0.70f, 0.96f, 1.00f, 1.00f);

    // Bộ sprite Pixel-Art độc quyền VAELSTRIDER (load 100% từ Resources)
    private Sprite spStoneFrame;
    private Sprite spRulePlaque;
    private Sprite spTileEmpty;
    private Sprite spTileActive;
    private Sprite spBtnStone;
    private Sprite spStarCrystal;

    private Canvas canvas;
    private GameObject rootPanel;
    private TextMeshProUGUI titleText;
    private TextMeshProUGUI cardTitleText;
    private TextMeshProUGUI ruleText;
    private RectTransform ruleDiagramContainer;
    private TextMeshProUGUI statusText;
    private TextMeshProUGUI btnUndoText, btnCloseText;
    private Button btnUndo;
    private RectTransform boardContainer;

    private PuzzlePreset currentPreset;
    private Action onSolvedCallback;
    private Action onClosedCallback;

    private int[,] clueNumbers;
    private bool[,] clueStars;
    private Image[,] cellBg;
    private Image[,] cellBorder;
    private Image[,] cellStarIcon;
    private TextMeshProUGUI[,] cellLabel;

    private readonly List<PlacedPiece> placedPieces = new List<PlacedPiece>();
    private readonly Stack<List<PlacedPiece>> undoStack = new Stack<List<PlacedPiece>>();
    private int nextPieceId = 1;
    private bool isDragging = false;
    private bool isCelebrating = false;
    private Vector2Int dragStart;
    private Vector2Int dragEnd;

    public static SurvivalRuneMosaicPuzzleUI EnsureInstance()
    {
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<SurvivalRuneMosaicPuzzleUI>();
        if (existing != null)
        {
            Instance = existing;
            return Instance;
        }
        GameObject go = new GameObject("SurvivalRuneMosaicPuzzle_UI");
        Instance = go.AddComponent<SurvivalRuneMosaicPuzzleUI>();
        return Instance;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        LoadThemeSprites();
        BuildUIShell();
    }

    private void OnEnable()
    {
        LocalizationManager.OnLanguageChanged += RefreshLocalizedTexts;
    }

    private void OnDisable()
    {
        LocalizationManager.OnLanguageChanged -= RefreshLocalizedTexts;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void RefreshLocalizedTexts()
    {
        if (currentPreset == null || titleText == null) return;
        titleText.text     = LocalizationManager.T(currentPreset.titleVi, currentPreset.titleEn);
        cardTitleText.text = LocalizationManager.T(currentPreset.cardNameVi, currentPreset.cardNameEn);
        ruleText.text      = LocalizationManager.T(currentPreset.ruleVi, currentPreset.ruleEn);
        if (btnUndoText != null)  btnUndoText.text  = LocalizationManager.T("QUAY LẠI", "UNDO");
        if (btnCloseText != null) btnCloseText.text = LocalizationManager.T("ĐÓNG", "CLOSE");
        if (rootPanel != null && rootPanel.activeSelf && !isCelebrating)
            RefreshBoardVisuals();
    }

    private void LoadThemeSprites()
    {
        spStoneFrame  = Resources.Load<Sprite>("Survival/RunePuzzle/stone_frame_9slice");
        spRulePlaque  = Resources.Load<Sprite>("Survival/RunePuzzle/parchment_card_9slice");
        spTileEmpty   = Resources.Load<Sprite>("Survival/RunePuzzle/rune_tile_empty");
        spTileActive  = Resources.Load<Sprite>("Survival/RunePuzzle/rune_tile_active");
        spBtnStone    = Resources.Load<Sprite>("Survival/RunePuzzle/btn_stone_9slice");
        spStarCrystal = Resources.Load<Sprite>("Survival/Items/item_star");
    }

    public void OpenPuzzle(int presetIndex, Action onSolved, Action onClosed)
    {
        if (spStoneFrame == null) LoadThemeSprites();
        if (rootPanel == null) BuildUIShell();

        onSolvedCallback = onSolved;
        onClosedCallback = onClosed;
        isCelebrating = false;
        isDragging = false;

        currentPreset = CreatePreset(presetIndex);
        placedPieces.Clear();
        undoStack.Clear();
        nextPieceId = 1;

        RefreshLocalizedTexts();

        BuildRuleExampleDiagram(currentPreset.requireOneStar);
        BuildBoardCells();
        RefreshBoardVisuals();

        rootPanel.SetActive(true);
        Time.timeScale = 0f;
    }

    public void ClosePuzzle(bool invokeCloseCallback = true)
    {
        isDragging = false;
        isCelebrating = false;
        if (rootPanel != null) rootPanel.SetActive(false);
        Time.timeScale = 1f;
        if (invokeCloseCallback) onClosedCallback?.Invoke();
    }

    // =========================================================================
    // BỘ SINH BÀI GIẢI NGẪU NHIÊN 100% CÓ ĐÁP ÁN KHỚP KHÍT (MỖI LẦN QUA CỬA LÀ 1 BÀI MỚI!)
    // =========================================================================
    private static PuzzlePreset CreatePreset(int index)
    {
        int normalized = Mathf.Abs(index) % 3;
        if (normalized == 0)
        {
            var p = new PuzzlePreset
            {
                cols = 4, rows = 4, requireOneStar = false,
                titleVi    = "PHONG ẤN PHIẾN ĐÁ (4x4)",
                titleEn    = "RUNE TABLET SEAL (4x4)",
                cardNameVi = "Khắc Mạch Cổ Ngữ",
                cardNameEn = "Rune Circuit Law",
                ruleVi     = "Kéo tạo các khối chữ nhật phủ kín phiến đá. Mỗi khối chứa đúng 1 số bằng số ô của khối (không vẽ đè).",
                ruleEn     = "Carve rectangles to fill the tablet. Each block holds 1 number equal to its tile count (no overlap)."
            };
            GenerateRandomPartition(p, maxPieceArea: 4, minPieces: 4, maxPieces: 6);
            return p;
        }
        else if (normalized == 1)
        {
            var p = new PuzzlePreset
            {
                cols = 5, rows = 5, requireOneStar = true,
                titleVi    = "PHONG ẤN TINH THỂ SAO (5x5)",
                titleEn    = "AETHEL CRYSTAL SEAL (5x5)",
                cardNameVi = "Mạch Tinh Thể Aethel",
                cardNameEn = "Aethel Crystal Law",
                ruleVi     = "Độ khó tăng! Mỗi khối chữ nhật phải chứa đúng 1 SỐ (= số ô) VÀ đúng 1 TINH THỂ SAO. Không vẽ đè.",
                ruleEn     = "Harder! Each rectangle must hold 1 NUMBER (= size) AND 1 STAR CRYSTAL. Cannot overlap."
            };
            GenerateRandomPartition(p, maxPieceArea: 6, minPieces: 6, maxPieces: 9);
            return p;
        }
        else
        {
            var p = new PuzzlePreset
            {
                cols = 6, rows = 6, requireOneStar = true,
                titleVi    = "ĐẠI PHONG ẤN ĐỀN CỔ (6x6)",
                titleEn    = "GRAND SANCTUARY SEAL (6x6)",
                cardNameVi = "Đại Mạch Tinh Thể",
                cardNameEn = "Grand Crystal Law",
                ruleVi     = "Mỗi khối chữ nhật phải chứa đúng 1 SỐ (= số ô) VÀ đúng 1 TINH THỂ SAO. Không vẽ đè.",
                ruleEn     = "Each rectangle must hold 1 NUMBER (= size) AND 1 STAR CRYSTAL. Cannot overlap."
            };
            GenerateRandomPartition(p, maxPieceArea: 8, minPieces: 8, maxPieces: 11);
            return p;
        }
    }

    private struct RawRect { public int x0, y0, x1, y1; public int W => x1 - x0 + 1; public int H => y1 - y0 + 1; public int Area => W * H; }

    private static void GenerateRandomPartition(PuzzlePreset preset, int maxPieceArea, int minPieces, int maxPieces)
    {
        var rects = new List<RawRect>
        {
            new RawRect { x0 = 0, y0 = 0, x1 = preset.cols - 1, y1 = preset.rows - 1 }
        };

        int targetPieces = UnityEngine.Random.Range(minPieces, maxPieces + 1);
        int safety = 0;

        while (safety++ < 80)
        {
            var splittable = new List<int>();
            int largestIdx = -1;
            int largestArea = 0;

            for (int i = 0; i < rects.Count; i++)
            {
                var r = rects[i];
                bool canSplitX = r.W >= 2 && (r.H >= 2 || r.W >= 4);
                bool canSplitY = r.H >= 2 && (r.W >= 2 || r.H >= 4);
                if (canSplitX || canSplitY)
                {
                    splittable.Add(i);
                    if (r.Area > largestArea)
                    {
                        largestArea = r.Area;
                        largestIdx = i;
                    }
                }
            }

            if (splittable.Count == 0) break;
            if (largestArea <= maxPieceArea && rects.Count >= targetPieces) break;

            int pickIdx = (largestArea > maxPieceArea)
                ? largestIdx
                : splittable[UnityEngine.Random.Range(0, splittable.Count)];

            RawRect cur = rects[pickIdx];

            var cuts = new List<(bool vertical, int cutPos)>();
            for (int cx = cur.x0; cx < cur.x1; cx++)
            {
                int leftArea  = (cx - cur.x0 + 1) * cur.H;
                int rightArea = (cur.x1 - cx) * cur.H;
                if (leftArea >= 2 && rightArea >= 2) cuts.Add((true, cx));
            }
            for (int cy = cur.y0; cy < cur.y1; cy++)
            {
                int botArea = cur.W * (cy - cur.y0 + 1);
                int topArea = cur.W * (cur.y1 - cy);
                if (botArea >= 2 && topArea >= 2) cuts.Add((false, cy));
            }

            if (cuts.Count == 0) break;

            var chosen = cuts[UnityEngine.Random.Range(0, cuts.Count)];
            rects.RemoveAt(pickIdx);
            if (chosen.vertical)
            {
                rects.Add(new RawRect { x0 = cur.x0, y0 = cur.y0, x1 = chosen.cutPos, y1 = cur.y1 });
                rects.Add(new RawRect { x0 = chosen.cutPos + 1, y0 = cur.y0, x1 = cur.x1, y1 = cur.y1 });
            }
            else
            {
                rects.Add(new RawRect { x0 = cur.x0, y0 = cur.y0, x1 = cur.x1, y1 = chosen.cutPos });
                rects.Add(new RawRect { x0 = cur.x0, y0 = chosen.cutPos + 1, x1 = cur.x1, y1 = cur.y1 });
            }
        }

        preset.solutions.Clear();
        foreach (var r in rects)
        {
            int numX = UnityEngine.Random.Range(r.x0, r.x1 + 1);
            int numY = UnityEngine.Random.Range(r.y0, r.y1 + 1);
            int starX = -1, starY = -1;

            if (preset.requireOneStar)
            {
                for (int tries = 0; tries < 12; tries++)
                {
                    int sx = UnityEngine.Random.Range(r.x0, r.x1 + 1);
                    int sy = UnityEngine.Random.Range(r.y0, r.y1 + 1);
                    if (sx != numX || sy != numY)
                    {
                        starX = sx; starY = sy;
                        break;
                    }
                }
                if (starX < 0) { starX = numX; starY = numY; }
            }

            preset.solutions.Add(new SolutionRect(r.x0, r.y0, r.x1, r.y1, numX, numY, preset.requireOneStar, starX, starY));
        }
    }

    // =========================================================================
    // LỊCH SỬ UNDO & XỬ LÝ KÉO / CHẠM (KHÔNG CHO VẼ ĐÈ LÊN Ô ĐÃ TÔ)
    // =========================================================================
    private void PushUndoSnapshot()
    {
        var snapshot = new List<PlacedPiece>(placedPieces.Count);
        for (int i = 0; i < placedPieces.Count; i++)
            snapshot.Add(placedPieces[i].Clone());
        undoStack.Push(snapshot);
    }

    private bool RectOverlapsExisting(int minX, int minY, int maxX, int maxY)
    {
        for (int i = 0; i < placedPieces.Count; i++)
        {
            var p = placedPieces[i];
            if (!(p.x1 < minX || p.x0 > maxX || p.y1 < minY || p.y0 > maxY))
                return true;
        }
        return false;
    }

    private void HandleCellDown(int x, int y)
    {
        if (isCelebrating) return;
        isDragging = true;
        dragStart = new Vector2Int(x, y);
        dragEnd = dragStart;
        RefreshBoardVisuals();
    }

    private void HandleCellEnter(int x, int y)
    {
        if (!isDragging || isCelebrating) return;
        dragEnd = new Vector2Int(x, y);
        RefreshBoardVisuals();
    }

    private void HandleCellUp(int x, int y)
    {
        if (!isDragging || isCelebrating) return;
        isDragging = false;

        int minX = Mathf.Min(dragStart.x, dragEnd.x);
        int maxX = Mathf.Max(dragStart.x, dragEnd.x);
        int minY = Mathf.Min(dragStart.y, dragEnd.y);
        int maxY = Mathf.Max(dragStart.y, dragEnd.y);

        if (minX == maxX && minY == maxY)
        {
            PlacedPiece existing = FindPieceAt(minX, minY);
            if (existing != null)
            {
                PushUndoSnapshot();
                placedPieces.Remove(existing);
                RefreshBoardVisuals();
                return;
            }
        }

        if (RectOverlapsExisting(minX, minY, maxX, maxY))
        {
            RefreshBoardVisuals();
            statusText.text = LocalizationManager.T(
                "Không thể khắc đè lên ô đã thắp sáng! Chạm mảnh cũ để gỡ hoặc bấm QUAY LẠI.",
                "Cannot overlap lit rune tiles! Tap a block to remove or press UNDO."
            );
            statusText.color = new Color(1f, 0.45f, 0.45f, 1f);
            return;
        }

        PushUndoSnapshot();
        var newPiece = new PlacedPiece
        {
            id = nextPieceId++,
            x0 = minX, y0 = minY, x1 = maxX, y1 = maxY,
            colorIndex = (nextPieceId - 1) % RuneEnergyPalette.Length
        };
        placedPieces.Add(newPiece);

        ValidateAllPieces();
        RefreshBoardVisuals();

        if (CheckSolved())
        {
            StartCoroutine(VictoryRoutine());
        }
    }

    private void OnUndoClicked()
    {
        if (isCelebrating || undoStack.Count == 0) return;
        isDragging = false;
        placedPieces.Clear();
        placedPieces.AddRange(undoStack.Pop());
        ValidateAllPieces();
        RefreshBoardVisuals();
    }

    private PlacedPiece FindPieceAt(int x, int y)
    {
        for (int i = 0; i < placedPieces.Count; i++)
        {
            var p = placedPieces[i];
            if (x >= p.x0 && x <= p.x1 && y >= p.y0 && y <= p.y1) return p;
        }
        return null;
    }

    private void ValidateAllPieces()
    {
        foreach (var p in placedPieces)
        {
            int area = (p.x1 - p.x0 + 1) * (p.y1 - p.y0 + 1);
            int numCount = 0;
            int targetArea = 0;
            int starCount = 0;

            for (int y = p.y0; y <= p.y1; y++)
            {
                for (int x = p.x0; x <= p.x1; x++)
                {
                    if (clueNumbers[x, y] > 0)
                    {
                        numCount++;
                        targetArea = clueNumbers[x, y];
                    }
                    if (clueStars[x, y]) starCount++;
                }
            }

            bool numOk  = (numCount == 1 && targetArea == area);
            bool starOk = !currentPreset.requireOneStar || (starCount == 1);
            p.isValid = numOk && starOk;
        }
    }

    private bool CheckSolved()
    {
        int totalCells = currentPreset.cols * currentPreset.rows;
        int covered = 0;
        foreach (var p in placedPieces)
        {
            if (!p.isValid) return false;
            covered += (p.x1 - p.x0 + 1) * (p.y1 - p.y0 + 1);
        }
        return covered == totalCells;
    }

    private IEnumerator VictoryRoutine()
    {
        isCelebrating = true;
        statusText.text = LocalizationManager.T("PHONG ẤN CỔ NGỮ ĐÃ MỞ!", "RUNE SEAL BROKEN!");
        statusText.color = VictoryGlowColor;

        for (int y = 0; y < currentPreset.rows; y++)
        {
            for (int x = 0; x < currentPreset.cols; x++)
            {
                if (spTileActive != null) cellBg[x, y].sprite = spTileActive;
                cellBg[x, y].color = VictoryGlowColor;
                cellBorder[x, y].color = new Color(1f, 0.94f, 0.65f, 1f);
            }
        }

        yield return new WaitForSecondsRealtime(0.55f);

        Action cb = onSolvedCallback;
        ClosePuzzle(invokeCloseCallback: false);
        cb?.Invoke();
    }

    // =========================================================================
    // CẬP NHẬT GIAO DIỆN PHIẾN ĐÁ CỔ NGỮ
    // =========================================================================
    private void RefreshBoardVisuals()
    {
        if (currentPreset == null || cellBg == null) return;

        int dragMinX = Mathf.Min(dragStart.x, dragEnd.x);
        int dragMaxX = Mathf.Max(dragStart.x, dragEnd.x);
        int dragMinY = Mathf.Min(dragStart.y, dragEnd.y);
        int dragMaxY = Mathf.Max(dragStart.y, dragEnd.y);

        bool dragBlocked = isDragging && !(dragMinX == dragMaxX && dragMinY == dragMaxY)
                           && RectOverlapsExisting(dragMinX, dragMinY, dragMaxX, dragMaxY);

        int coveredCount = 0;
        int validPieces = 0;
        foreach (var p in placedPieces)
        {
            coveredCount += (p.x1 - p.x0 + 1) * (p.y1 - p.y0 + 1);
            if (p.isValid) validPieces++;
        }

        for (int y = 0; y < currentPreset.rows; y++)
        {
            for (int x = 0; x < currentPreset.cols; x++)
            {
                bool inDrag = isDragging && x >= dragMinX && x <= dragMaxX && y >= dragMinY && y <= dragMaxY;
                PlacedPiece piece = FindPieceAt(x, y);

                if (inDrag)
                {
                    ApplyTileSprite(cellBg[x, y], spTileActive);
                    cellBg[x, y].color = dragBlocked ? DragPreviewBlocked : DragPreviewValid;
                    cellBorder[x, y].color = dragBlocked
                        ? new Color(1f, 0.32f, 0.32f, 1f)
                        : new Color(1f, 0.92f, 0.54f, 1f);
                }
                else if (piece != null)
                {
                    ApplyTileSprite(cellBg[x, y], spTileActive);
                    Color baseCol = RuneEnergyPalette[piece.colorIndex % RuneEnergyPalette.Length];
                    cellBg[x, y].color = piece.isValid ? baseCol : Color.Lerp(baseCol, InvalidTintColor, 0.58f);
                    cellBorder[x, y].color = piece.isValid
                        ? new Color(0.96f, 0.84f, 0.46f, 0.95f)
                        : new Color(0.95f, 0.28f, 0.28f, 0.95f);
                }
                else
                {
                    ApplyTileSprite(cellBg[x, y], spTileEmpty);
                    cellBg[x, y].color = spTileEmpty != null ? EmptyTint : new Color(0.16f, 0.14f, 0.20f, 1f);
                    cellBorder[x, y].color = new Color(0.28f, 0.24f, 0.34f, 0.85f);
                }

                // Hiển thị Số khắc nổi & Icon Tinh Thể Sao Xanh (item_star.png)
                int num = clueNumbers[x, y];
                bool star = clueStars[x, y];

                if (cellStarIcon[x, y] != null)
                {
                    bool showSpriteStar = star && spStarCrystal != null;
                    cellStarIcon[x, y].gameObject.SetActive(showSpriteStar);
                    if (showSpriteStar)
                    {
                        cellStarIcon[x, y].sprite = spStarCrystal;
                        cellStarIcon[x, y].color = Color.white;
                    }
                }

                if (num > 0)
                {
                    cellLabel[x, y].text = num.ToString();
                    cellLabel[x, y].color = (piece != null && piece.isValid)
                        ? new Color(1f, 0.96f, 0.82f, 1f)
                        : new Color(0.96f, 0.92f, 0.84f, 1f);
                }
                else if (star && spStarCrystal == null)
                {
                    cellLabel[x, y].text = "*";
                    cellLabel[x, y].color = new Color(0.58f, 0.92f, 1f, 1f);
                }
                else
                {
                    cellLabel[x, y].text = "";
                }
            }
        }

        if (btnUndo != null) btnUndo.interactable = undoStack.Count > 0;

        int total = currentPreset.cols * currentPreset.rows;
        if (isDragging)
        {
            if (dragBlocked)
            {
                statusText.text = LocalizationManager.T("Vướng ô đã thắp sáng! Không thể khắc đè.", "Blocked! Cannot overlap lit tiles.");
                statusText.color = new Color(1f, 0.45f, 0.45f, 1f);
            }
            else
            {
                int dragArea = (dragMaxX - dragMinX + 1) * (dragMaxY - dragMinY + 1);
                statusText.text = LocalizationManager.T($"Đang nối mạch: {dragArea} ô", $"Carving circuit: {dragArea} tiles");
                statusText.color = new Color(0.65f, 0.94f, 1f, 1f);
            }
        }
        else
        {
            statusText.text = LocalizationManager.T(
                $"Mạch đã thắp: {coveredCount}/{total} ô  -  Khối chuẩn: {validPieces}/{placedPieces.Count}",
                $"Lit tiles: {coveredCount}/{total}  -  Valid circuits: {validPieces}/{placedPieces.Count}"
            );
            statusText.color = new Color(0.84f, 0.80f, 0.72f, 1f);
        }
    }

    private static void ApplyTileSprite(Image img, Sprite sp)
    {
        if (sp == null) return;
        img.sprite = sp;
        img.type = Image.Type.Sliced;
        img.pixelsPerUnitMultiplier = 0.5f;
    }

    // =========================================================================
    // HÌNH MINH HỌA PHIẾN ĐÁ CỔ NGỮ TRONG THẺ LUẬT (PHONG CÁCH RIÊNG VAELSTRIDER!)
    // =========================================================================
    private void BuildRuleExampleDiagram(bool withStars)
    {
        for (int i = ruleDiagramContainer.childCount - 1; i >= 0; i--)
        {
            Destroy(ruleDiagramContainer.GetChild(i).gameObject);
        }

        int[,] regionId = new int[3, 3]
        {
            { 2, 0, 0 },
            { 2, 0, 0 },
            { 1, 1, 1 }
        };

        Color[] sampleColors =
        {
            new Color(0.24f, 0.70f, 0.78f, 1f), // Lam Aethel
            new Color(0.82f, 0.58f, 0.22f, 1f), // Vàng Đồng Cổ
            new Color(0.56f, 0.34f, 0.76f, 1f)  // Tím Hư Không
        };

        float cell = 34f;
        float startX = -cell;
        float startY = -cell;

        for (int y = 0; y < 3; y++)
        {
            for (int x = 0; x < 3; x++)
            {
                int rid = regionId[x, y];
                GameObject cGo = new GameObject($"Ex_{x}_{y}");
                cGo.transform.SetParent(ruleDiagramContainer, false);
                var rt = cGo.AddComponent<RectTransform>();
                rt.anchorMin = new Vector2(0.5f, 0.5f);
                rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(cell, cell);
                rt.anchoredPosition = new Vector2(startX + x * cell, startY + y * cell);

                var bg = cGo.AddComponent<Image>();
                if (spTileActive != null)
                {
                    bg.sprite = spTileActive;
                    bg.type = Image.Type.Sliced;
                }
                bg.color = sampleColors[rid];

                bool diffLeft   = (x == 0) || (regionId[x - 1, y] != rid);
                bool diffRight  = (x == 2) || (regionId[x + 1, y] != rid);
                bool diffBottom = (y == 0) || (regionId[x, y - 1] != rid);
                bool diffTop    = (y == 2) || (regionId[x, y + 1] != rid);

                AddEdgeLine(cGo.transform, diffLeft,   new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(3f, 0f));
                AddEdgeLine(cGo.transform, diffRight,  new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(3f, 0f));
                AddEdgeLine(cGo.transform, diffBottom, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 3f));
                AddEdgeLine(cGo.transform, diffTop,    new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 3f));

                string numStr = "";
                bool showStar = false;
                if (x == 0 && y == 2) numStr = "4";
                else if (x == 2 && y == 2) numStr = "3";
                else if (x == 0 && y == 0) numStr = "2";
                else if (withStars && ((x == 1 && y == 1) || (x == 2 && y == 0) || (x == 1 && y == 0))) showStar = true;

                if (!string.IsNullOrEmpty(numStr))
                {
                    var lbl = CreateText(cGo.transform, "Sym", Vector2.zero, new Vector2(cell, cell), 18, Color.white);
                    lbl.fontStyle = FontStyles.Bold;
                    lbl.text = numStr;
                }
                else if (showStar)
                {
                    if (spStarCrystal != null)
                    {
                        GameObject sGo = new GameObject("StarEx");
                        sGo.transform.SetParent(cGo.transform, false);
                        var srt = sGo.AddComponent<RectTransform>();
                        srt.anchorMin = new Vector2(0.5f, 0.5f);
                        srt.anchorMax = new Vector2(0.5f, 0.5f);
                        srt.sizeDelta = new Vector2(22f, 22f);
                        var simg = sGo.AddComponent<Image>();
                        simg.sprite = spStarCrystal;
                        simg.preserveAspect = true;
                        simg.raycastTarget = false;
                    }
                    else
                    {
                        var lbl = CreateText(cGo.transform, "Sym", Vector2.zero, new Vector2(cell, cell), 18, new Color(0.75f, 0.96f, 1f, 1f));
                        lbl.text = "*";
                    }
                }
            }
        }
    }

    private static void AddEdgeLine(Transform parent, bool thick, Vector2 anchorMin, Vector2 anchorMax, Vector2 sizeDelta)
    {
        GameObject line = new GameObject("Edge");
        line.transform.SetParent(parent, false);
        var rt = line.AddComponent<RectTransform>();
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        rt.sizeDelta = thick ? sizeDelta : sizeDelta * 0.35f;
        var img = line.AddComponent<Image>();
        img.color = thick ? new Color(0.96f, 0.86f, 0.56f, 0.95f) : new Color(0.08f, 0.07f, 0.10f, 0.35f);
        img.raycastTarget = false;
    }

    // =========================================================================
    // DỰNG UI CANVAS PHIẾN ĐÁ BAZAN & ĐỒNG CỔ (SOULSLIKE VAELSTRIDER)
    // =========================================================================
    private void BuildUIShell()
    {
        canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 180;

        var scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;

        gameObject.AddComponent<GraphicRaycaster>();

        rootPanel = new GameObject("RootPanel");
        rootPanel.transform.SetParent(transform, false);
        var rootRt = rootPanel.AddComponent<RectTransform>();
        rootRt.anchorMin = Vector2.zero;
        rootRt.anchorMax = Vector2.one;
        rootRt.offsetMin = Vector2.zero;
        rootRt.offsetMax = Vector2.zero;
        var dimImg = rootPanel.AddComponent<Image>();
        dimImg.color = new Color(0.03f, 0.03f, 0.05f, 0.90f);

        // Khung Phiến Đá Bazan Đinh Đồng 9-Slice
        GameObject frame = new GameObject("RuneTabletFrame");
        frame.transform.SetParent(rootPanel.transform, false);
        var frameRt = frame.AddComponent<RectTransform>();
        frameRt.anchorMin = new Vector2(0.5f, 0.5f);
        frameRt.anchorMax = new Vector2(0.5f, 0.5f);
        frameRt.sizeDelta = new Vector2(940f, 1020f);
        var frameImg = frame.AddComponent<Image>();
        if (spStoneFrame != null)
        {
            frameImg.sprite = spStoneFrame;
            frameImg.type = Image.Type.Sliced;
            frameImg.pixelsPerUnitMultiplier = 0.65f;
            frameImg.color = Color.white;
        }
        else
        {
            frameImg.color = new Color(0.11f, 0.10f, 0.14f, 0.98f);
        }

        // Tiêu đề cổ ngữ màu vàng đồng sáng (nằm gọn trong lòng viền đồng)
        titleText = CreateText(frame.transform, "Title", new Vector2(0f, 422f), new Vector2(800f, 50f), 34, new Color(0.96f, 0.85f, 0.54f, 1f));
        titleText.fontStyle = FontStyles.Bold;

        // Bảng Luật Da Cổ & Đồng Khắc (Tối ấm, đồng bộ 100% HUD Sinh Tồn)
        GameObject ruleCard = new GameObject("RuneRulePlaque");
        ruleCard.transform.SetParent(frame.transform, false);
        var cardRt = ruleCard.AddComponent<RectTransform>();
        cardRt.anchorMin = new Vector2(0.5f, 0.5f);
        cardRt.anchorMax = new Vector2(0.5f, 0.5f);
        cardRt.anchoredPosition = new Vector2(0f, 322f);
        cardRt.sizeDelta = new Vector2(760f, 128f);
        var cardImg = ruleCard.AddComponent<Image>();
        if (spRulePlaque != null)
        {
            cardImg.sprite = spRulePlaque;
            cardImg.type = Image.Type.Sliced;
            cardImg.pixelsPerUnitMultiplier = 0.65f;
            cardImg.color = Color.white;
        }
        else
        {
            cardImg.color = new Color(0.18f, 0.15f, 0.14f, 0.98f);
        }

        // Hình minh họa mini bên trái Bảng Luật
        GameObject diagGo = new GameObject("RuleDiagram");
        diagGo.transform.SetParent(ruleCard.transform, false);
        ruleDiagramContainer = diagGo.AddComponent<RectTransform>();
        ruleDiagramContainer.anchorMin = new Vector2(0.5f, 0.5f);
        ruleDiagramContainer.anchorMax = new Vector2(0.5f, 0.5f);
        ruleDiagramContainer.anchoredPosition = new Vector2(-300f, 0f);
        ruleDiagramContainer.sizeDelta = new Vector2(104f, 104f);

        // Chữ luật màu vàng ngà trên nền da cổ tối
        cardTitleText = CreateText(ruleCard.transform, "CardTitle", new Vector2(68f, 34f), new Vector2(560f, 34f), 25, new Color(0.98f, 0.86f, 0.54f, 1f));
        cardTitleText.alignment = TextAlignmentOptions.Left;
        cardTitleText.fontStyle = FontStyles.Bold;

        ruleText = CreateText(ruleCard.transform, "CardDesc", new Vector2(68f, -18f), new Vector2(560f, 70f), 19, new Color(0.88f, 0.84f, 0.76f, 1f));
        ruleText.alignment = TextAlignmentOptions.TopLeft;
        ruleText.textWrappingMode = TextWrappingModes.Normal;

        // Lòng Phiến Đá chứa lưới cổ ngữ
        GameObject boardGo = new GameObject("BoardContainer");
        boardGo.transform.SetParent(frame.transform, false);
        boardContainer = boardGo.AddComponent<RectTransform>();
        boardContainer.anchorMin = new Vector2(0.5f, 0.5f);
        boardContainer.anchorMax = new Vector2(0.5f, 0.5f);
        boardContainer.anchoredPosition = new Vector2(0f, -30f);
        boardContainer.sizeDelta = new Vector2(524f, 524f);
        var boardBg = boardGo.AddComponent<Image>();
        boardBg.color = new Color(0.06f, 0.05f, 0.09f, 0.98f);

        // Thanh trạng thái
        statusText = CreateText(frame.transform, "Status", new Vector2(0f, -322f), new Vector2(800f, 40f), 22, new Color(0.86f, 0.82f, 0.74f, 1f));

        // 2 Nút Đá Khắc Sắc Nét căn giữa: QUAY LẠI (Undo) / ĐÓNG (đã bỏ nút Gợi Ý)
        btnUndoText  = CreateButton(frame.transform, "BtnUndo",  new Vector2(-145f, -392f), new Vector2(240f, 64f), new Color(0.76f, 0.56f, 0.22f, 1f), OnUndoClicked, out btnUndo);
        btnCloseText = CreateButton(frame.transform, "BtnClose", new Vector2( 145f, -392f), new Vector2(240f, 64f), new Color(0.72f, 0.26f, 0.28f, 1f), () => ClosePuzzle(true), out _);

        rootPanel.SetActive(false);
    }

    private void BuildBoardCells()
    {
        for (int i = boardContainer.childCount - 1; i >= 0; i--)
        {
            Destroy(boardContainer.GetChild(i).gameObject);
        }

        int cols = currentPreset.cols;
        int rows = currentPreset.rows;

        clueNumbers  = new int[cols, rows];
        clueStars    = new bool[cols, rows];
        cellBg       = new Image[cols, rows];
        cellBorder   = new Image[cols, rows];
        cellStarIcon = new Image[cols, rows];
        cellLabel    = new TextMeshProUGUI[cols, rows];

        foreach (var sol in currentPreset.solutions)
        {
            clueNumbers[sol.numX, sol.numY] = sol.area;
            if (sol.hasStar && sol.starX >= 0 && sol.starY >= 0)
                clueStars[sol.starX, sol.starY] = true;
        }

        float boardSize = 504f;
        float gap = 5f;
        float cellSize = Mathf.Min((boardSize - gap * (cols + 1)) / cols, (boardSize - gap * (rows + 1)) / rows);
        float startX = -((cols * cellSize + (cols - 1) * gap) * 0.5f) + cellSize * 0.5f;
        float startY = -((rows * cellSize + (rows - 1) * gap) * 0.5f) + cellSize * 0.5f;

        for (int y = 0; y < rows; y++)
        {
            for (int x = 0; x < cols; x++)
            {
                GameObject cellGo = new GameObject($"Cell_{x}_{y}");
                cellGo.transform.SetParent(boardContainer, false);
                var rt = cellGo.AddComponent<RectTransform>();
                rt.anchorMin = new Vector2(0.5f, 0.5f);
                rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(cellSize, cellSize);
                rt.anchoredPosition = new Vector2(startX + x * (cellSize + gap), startY + y * (cellSize + gap));

                var borderImg = cellGo.AddComponent<Image>();
                borderImg.color = new Color(0.28f, 0.24f, 0.34f, 0.85f);
                cellBorder[x, y] = borderImg;

                GameObject fillGo = new GameObject("Fill");
                fillGo.transform.SetParent(cellGo.transform, false);
                var fillRt = fillGo.AddComponent<RectTransform>();
                fillRt.anchorMin = Vector2.zero;
                fillRt.anchorMax = Vector2.one;
                fillRt.offsetMin = new Vector2(3f, 3f);
                fillRt.offsetMax = new Vector2(-3f, -3f);
                var fillImg = fillGo.AddComponent<Image>();
                ApplyTileSprite(fillImg, spTileEmpty);
                fillImg.raycastTarget = false;
                cellBg[x, y] = fillImg;

                // Icon Tinh Thể Sao Xanh thật (item_star.png)
                GameObject starGo = new GameObject("StarCrystal");
                starGo.transform.SetParent(cellGo.transform, false);
                var starRt = starGo.AddComponent<RectTransform>();
                starRt.anchorMin = new Vector2(0.5f, 0.5f);
                starRt.anchorMax = new Vector2(0.5f, 0.5f);
                float iconSz = cellSize * 0.54f;
                starRt.sizeDelta = new Vector2(iconSz, iconSz);
                var starImg = starGo.AddComponent<Image>();
                starImg.preserveAspect = true;
                starImg.raycastTarget = false;
                starGo.SetActive(false);
                cellStarIcon[x, y] = starImg;

                var lbl = CreateText(cellGo.transform, "Label", Vector2.zero, new Vector2(cellSize, cellSize),
                    cols <= 4 ? 44 : (cols == 5 ? 36 : 30), Color.white);
                lbl.fontStyle = FontStyles.Bold;
                lbl.raycastTarget = false;
                cellLabel[x, y] = lbl;

                var cellInput = cellGo.AddComponent<MosaicCellPointerHandler>();
                cellInput.Init(x, y, HandleCellDown, HandleCellEnter, HandleCellUp);
            }
        }
    }

    private static TextMeshProUGUI CreateText(Transform parent, string name, Vector2 pos, Vector2 size, float fontSize, Color color)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.fontSize = fontSize;
        tmp.color = color;
        tmp.alignment = TextAlignmentOptions.Center;
        return tmp;
    }

    private TextMeshProUGUI CreateButton(Transform parent, string name, Vector2 pos, Vector2 size, Color bgColor, Action onClick, out Button button)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;

        var img = go.AddComponent<Image>();
        if (spBtnStone != null)
        {
            img.sprite = spBtnStone;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 0.45f;
        }
        img.color = bgColor;

        button = go.AddComponent<Button>();
        button.targetGraphic = img;
        var colors = button.colors;
        colors.normalColor      = Color.white;
        colors.highlightedColor = new Color(1.08f, 1.08f, 1.08f, 1f);
        colors.pressedColor     = new Color(0.86f, 0.86f, 0.86f, 1f);
        colors.selectedColor    = Color.white;
        colors.disabledColor    = new Color(0.66f, 0.64f, 0.62f, 0.96f); // Không làm mờ 50% trong suốt!
        button.colors = colors;
        button.onClick.AddListener(() => onClick?.Invoke());

        var txt = CreateText(go.transform, "Label", Vector2.zero, size, 24, new Color(0.98f, 0.95f, 0.88f, 1f));
        txt.fontStyle = FontStyles.Bold;
        txt.raycastTarget = false;
        return txt;
    }

    private class MosaicCellPointerHandler : MonoBehaviour, IPointerDownHandler, IPointerEnterHandler, IPointerUpHandler
    {
        private int cx, cy;
        private Action<int, int> onDown, onEnter, onUp;

        public void Init(int x, int y, Action<int, int> down, Action<int, int> enter, Action<int, int> up)
        {
            cx = x; cy = y;
            onDown = down; onEnter = enter; onUp = up;
        }

        public void OnPointerDown(PointerEventData eventData)  => onDown?.Invoke(cx, cy);
        public void OnPointerEnter(PointerEventData eventData) => onEnter?.Invoke(cx, cy);
        public void OnPointerUp(PointerEventData eventData)    => onUp?.Invoke(cx, cy);
    }
}
