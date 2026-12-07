---
name: vaelstrider-survival-mode
description: Quy tắc kiến trúc, thiết kế và lập trình chuẩn cho Chế Độ Sinh Tồn Khám Phá (Exploration Survival Mode) trên scene Map4_CrimsonLair.unity của dự án VAELSTRIDER: RUINBOUND (Unity 6 URP 2D, Android Mobile-First 60 FPS). Áp dụng mọi khi chỉnh sửa địa hình, UI, quái vật, khai thác tài nguyên, chu kỳ ngày-đêm hoặc hệ thống lưu thế giới cho Chế Độ Sinh Tồn.
---

# VAELSTRIDER: RUINBOUND — Chế Độ Sinh Tồn Khám Phá (`Exploration Survival Mode`)

## 1. QUY TẮC VÀNG SỐ 1: CÔ LẬP TUYỆT ĐỐI VỚI CHẾ ĐỘ STORY
- **KHÔNG ĐƯỢC PHÉP** thay đổi hành vi, UI, cân bằng, Augment, Linh Hồn (`AethelShard`), `GameOverUI`, hay `PlayerLevelUpFX` của chế độ Story (`Map1_Thestart`, `Map2_ValleyRuin`, `Map3_ForgottenMemories`).
- **Tướng độc quyền Sinh Tồn:** Khi vào từ nút `SINH TỒN KHÁM PHÁ`, màn hình Chọn Tướng **khóa toàn bộ tướng khác và chỉ cho phép xuất trận bằng `Vaelstrider` (Player 1)** kèm thông báo lý do song ngữ VI/EN (do có bộ hoạt ảnh câu cá & sinh tồn riêng).
- **Tối ưu chặt cây / đập đá 0ms lag:** Tắt `CompositeCollider2D` trên `Cay_Goc` & `Da` (dùng `TilemapCollider2D` cục bộ) + xóa ô theo lô `SetTiles()` để không bao giờ dựng lại collider toàn bản đồ `650×456` khi chặt 1 cây!
- Mọi nhánh logic can thiệp vào script dùng chung (`PlayerHealth`, `PlayerLevelSystem`, `PlayerLevelUpFX`, `GameAutoBootstrap`, `MinimapHUD`, `FullscreenMapUI`, `SoundManager`, `CameraFollow`) **BẮT BUỘC** bọc trong kiểm tra `SurvivalWorldSaveManager.IsSurvivalScene()` (nhận diện `Map4` / `Crimson` / `Survival`).
- Dữ liệu thế giới Sinh Tồn lưu **tách biệt 100%** trong `Application.persistentDataPath/survival_world_save.json` — không ghi đè dữ liệu Story hay `AccountDatabase`.

---

## 2. KIẾN TRÚC THẾ GIỚI MỞ & CÁC LỚP GRID TILEMAP (`Map4_CrimsonLair.unity`)

Bản đồ Sinh Tồn là thế giới mở lớn (`~650 × 456` ô) tự xây bằng Tilemap. **Không bao giờ** gọi `ClearAllTiles()` lên các lớp người chơi đã vẽ nếu không có yêu cầu tường minh.

| Lớp Tilemap | `Order in Layer` | Collider | Vai trò & Quy tắc |
| :--- | :---: | :---: | :--- |
| **`MatDat`** | `-500` | Không | Nền đồng cỏ chính (`Tileset-Terrain2` 22 mẫu xanh đặc, trộn Perlin + Hash). |
| **`MatHo`** | `-480` | Tắt runtime | Hồ nước tương tác 2D (`InteractivePixelWater2D` tự tách cụm nhiều hồ độc lập, ngủ đông khi cách >42m, tạo lớp cát đáy hồ & bãi cát ven bờ). **Cấm đặt cây/cỏ/hoa/đá đè lên mặt hồ!** |
| **`Co`** | `-450` | Không | Cỏ / sỏi nhỏ trang trí đi qua được. |
| **`Tuong`** | `10` | `CompositeCollider2D` | Vách núi, tường bao ngoài, bờ đá hồ, và **Tháp Đá Cam** (`Atlas-Props_71..137`, không được chặt nhầm như cây). |
| **`DatCao_Tang1`** | `15` | Không | Mặt sàn vùng đất cao Tầng 1 (Camera tự zoom gần ~8.5%). |
| **`DatCao_Tang2`** | `16` | Không | Mặt sàn đỉnh núi Tầng 2 (Camera tự zoom sâu ~17%). |
| **`BacThem`** | `20` | Không | **CHỈ vẽ đúng bậc thang đá** nối các tầng. Kích hoạt bụi đất cát phía sau gót chân & Camera zoom mượt (`TilemapStairStepFX`). |
| **`BacThem_Thanh`** | `25` | `CompositeCollider2D` | 2 thành lan can đá hai bên cầu thang chặn mép. |
| **`Da`** | `30` | `CompositeCollider2D` | Tảng đá lớn & Trụ đá cổ (`Atlas-Props`). Có thể đập bằng Attack (3 nhát → rớt Đá). |
| **`Cay_Goc`** | `1000` | `CompositeCollider2D` | Gốc cây cổ thụ (2 hàng đáy của mẫu 4×6). Có thể chặt bằng Attack (3 nhát → đổ cây rớt Gỗ). |
| **`Cay`** | `16000` | Không | Tán lá cây (4 hàng trên của mẫu 4×6, `> max 15000` của `AutoDepthSort`). Gắn `TilemapCanopyOcclusionFader` + Shader **`Vaelstrider/CanopyCircularCutout`** mở **vòng tròn nhìn xuyên thấu mềm** CHỈ khi thân Player thực sự đứng sau tán lá. |

### Quy tắc Zero-Seam Tilemap (Chống đường kẽ đen):
- Toàn bộ tileset (`Tileset-Terrain2.png`, `Atlas-Props.png`) phải đặt `FilterMode.Point`, `mipmapEnabled = false`, `wrapMode = Clamp`, `Uncompressed` và đóng gói vào `SurvivalTerrain_ZeroSeam.spriteatlas` (`padding = 4`).
- `Camera.allowMSAA = false` và `Camera.backgroundColor = new Color(0.47f, 0.58f, 0.27f, 1f)`.

---

## 3. CƠ CHẾ GAMEPLAY CỐT LÕI (SURVIVAL CORE LOOP)

### A. Khai Thác Tài Nguyên Bằng Đòn Đánh Thường (`SurvivalResourceHarvester.cs`)
- **KHÔNG dùng nút phụ (`CHẶT CÂY (E)`)**: Mọi thao tác chặt cây & đập đá thực hiện trực tiếp bằng nút **Attack** (vung kiếm thường) của mọi tướng.
- **Vùng chém chuẩn xác theo hướng nhìn:** Tính `hitOrigin = pPos + facingDir * 0.78f`, bán kính hẹp (`~1.45m`), gom cụm **CHỈ theo 4 hướng thẳng** (không đi chéo để không dính 2 trụ đá gần nhau).
- **Hiệu ứng Hurt:** Rung lắc `Tilemap.SetTransformMatrix` 3 nhịp + chớp sáng `SetColor` + bắn mảnh gỗ/lá hoặc mảnh đá/tia lửa.
- **QUY TẮC KÍCH THƯỚC TÀI NGUYÊN (BẮT BUỘC CHO MỌI VẬT THỂ CÓ KÍCH CỠ KHÁC NHAU):** Mọi vật thể/tài nguyên khai thác có kích thước lớn nhỏ khác nhau (**Đá, Cây, Mỏ khoáng, Tinh thể...**) **BẮT BUỘC** tỷ lệ thuận cả **độ bền (số nhát đánh để phá)** LẪN **sản lượng rớt ra** theo kích thước thực tế (`tileFootprint` / cỡ vật thể):
  - **Đá (`Da`):** Nhỏ (`1–2` ô) = 2 nhát → 1–2 Đá; Vừa (`3–4` ô) = 3 nhát → 2–4 Đá; Lớn (`5–8` ô) = 5 nhát → 4–6 Đá; Khổng lồ (`9+` ô) = 7 nhát → 6–9 Đá.
  - **Cây (`Cay_Goc + Cay`):** Nhỏ (`<=6` ô) = 2 nhát → 2–3 Gỗ; Vừa (`7–12` ô) = 3 nhát → 3–4 Gỗ; Lớn (`13–20` ô) = 5 nhát → 4–6 Gỗ; Cổ thụ (`21+` ô) = 6 nhát → 6–8 Gỗ.
  - Luôn dùng `GetCanonicalAnchor` (ô nhỏ nhất trong cụm) để đánh từ hướng nào cũng cộng chung 1 bộ đếm, và hiện popup `hits/maxHits` với vật thể lớn (`maxHits >= 4`).
- **Hồ nước vật lý 3 tầng độ sâu + Bơi 4 Hướng + Thanh Hơi Thở (`InteractivePixelWater2D.cs`, `SpriteWaterClip2D.shader`):**
  - Tự động cắt ẩn hoàn toàn phần cơ thể chìm dưới mặt nước trực tiếp trên GPU bằng shader **`SpriteWaterClip2D.shader` (`if (worldY < _ClipWorldY) discard;`)** (kèm vòng bọt sóng trắng ngay mép cắt mặt nước), 0 phụ thuộc `SpriteMask`/Stencil.
  - **Tầng 1 Nông (`0.0–0.30`):** Ngập mắt cá (`0.14–0.22m`), tốc độ `90%`.
  - **Tầng 2 Trung bình (`0.30–0.65`):** Ngập đầu gối → ngang hông (`0.22–0.44m`), lực cản nước giảm tốc còn `68%`.
  - **Tầng 3 Sâu / Bơi (`> 0.65`):** Ngập tới ngực/vai (`0.46–0.64m`), bơi chậm `46%`, tự chạy **animation quạt tay bơi 4 hướng 8-frame** (`Resources/Survival/Swimming/swim_down/up/left/right.png`, `8.5 FPS` khi bơi / `3.5 FPS` khi đứng nước; bản gốc lưu gọn trong `Assets/ART/Map5/Swimming/`), tốn **Thanh Thể Lực Bơi (`Stamina`)** nổi gọn trên đầu Player (**Xanh lá → Vàng → Nhấp nháy đỏ**, `-10.5/s` khi bơi, `-5.5/s` khi đứng nước; hồi `+28/s` khi vào bờ/nước nông; cạn thể lực trừ `-8 HP/s` + popup `KIỆT SỨC! / EXHAUSTED!`), **VÀ khóa hoàn toàn mọi chiêu (`Attack`, `Dash`, `Skill`, `Btn_SurvivalFish`) kèm hiển thị ổ khóa vàng trên tất cả nút** cho đến khi bơi về nước nông/lên bờ.
- **Tái tạo tự nhiên:**
  - **Cây (`Cay_Goc` + `Cay`):** Đốn xong để lại **Mầm Non** (`tree_sprout.png`, `0–45s`) → lớn thành **Cây Con** (`tree_sapling.png`, `45–95s`) → nở thành **Cây Cổ Thụ 4×6** (`>= 95s` & Player cách >3.5m để không kẹt).
  - **Đá (`Da`):** Chỉ tái tạo âm thầm khi **qua ngày mới** (hoặc 180s) **VÀ Player ở xa ngoài tầm nhìn (`> 35m`)**.

### B. Tài Nguyên, Độ No & Túi Đồ (`SurvivalInventorySystem.cs`)
- **Nguyên tắc tinh gọn:** Chỉ đưa vào UI và bảng drop những tài nguyên & cơ chế **đã làm hoàn thiện** (hiện tại: **Gỗ**, **Đá**, **Thịt**, **Cá Tươi**). Không thêm vật phẩm "cho có".
- **Vật phẩm rơi ra đất (`SurvivalLootDrop`):** Phóng to `0.95x`, `sortingOrder = 16250`, nảy vòng cung và nằm rõ trên mặt đất `0.85s` trước khi hút vào Player.
- **Vứt đồ (`GỠ BỎ (-1)`):** Văng vật phẩm ra ngoài (`1.5–2.2m`) và **khóa nhặt trong 10 giây** (chuẩn bị cho cơ chế độ nặng của Bag).
- **Thanh Độ No (Hunger) đồng bộ Soulslike:** Thiết kế thanh mảnh tối viền đồng-vàng (`280×22`) kèm vệt bóng trên, icon bao tử nhỏ bên trái và chữ `%` căn phải bên trong thanh — đồng bộ 100% với 3 thanh HP / Năng Lượng / XP phía trên. Khi `< 20%`, thanh chuyển đỏ và **trừ 5% Máu tối đa mỗi 3 giây**.
- **Hệ Thống Trọng Lượng Túi Đồ & Vật Phẩm (`Weight / Encumbrance`):** Mỗi vật phẩm có cân nặng thực tế (`Gỗ 0.8kg`, `Đá 1.5kg`, `Thịt/Cá 0.4kg`, `Món chín 0.3–0.35kg`, `Cần Câu Vàng 1.2kg`, `Lửa Trại 3.5kg`, `Bàn Chế Tạo 4.0kg`). Sức mang tối đa `120kg + 15kg/cấp`. Hiển thị rõ cân nặng trên **từng ô Túi Đồ**, trong **Bảng Chi Tiết** (`kg/cái • Tổng kg`), và **Thanh Tổng Trọng Lượng** ở đáy Túi Đồ (`80–99%` = **TÚI NẶNG `-18%` tốc độ**, `>= 100%` = **QUÁ TẢI `-45%` tốc độ** + huy hiệu cảnh báo cạnh thanh Độ No).
- **Túi Đồ chuẩn RPG:** Nút `TÚI ĐỒ` (icon `icon_bag.png`) đặt riêng cạnh phải dưới Minimap. Bấm vào từng ô vật phẩm mở **Bảng Chi Tiết** bên phải màn hình gồm mô tả, trọng lượng + nút hành động (`DÙNG` / `ĐẶT XUỐNG` / `GỠ BỎ (-1)`).

### B2. Hệ Thống Câu Cá 4 Hướng Chuẩn Play Together (`SurvivalFishingSystem.cs`, `SurvivalLakeEcosystem.cs`)
- **Bóng cá bí ẩn 4 cỡ dưới nước:** Mọi sinh vật dưới hồ chỉ hiển thị **bóng tối xanh-đen mờ** theo 4 cỡ bóng (**Nhỏ `S` / Vừa `M` / Lớn `L` / Khổng Lồ `XL` ánh gợn nhẹ**), lội nước sát gần sẽ làm bóng hoảng sợ biến mất, ngủ đông `0% CPU` khi xa >28m.
- **Nút vòng tròn đồng bộ cụm chiêu + Tùy Chỉnh Nút:** Toàn bộ nút tròn trong Chế Độ Sinh Tồn (`Attack`, `Dash`, `Skill`, `Btn_SurvivalFish`, `Btn_SurvivalBag`, `Btn_SurvivalCraft`) tự động dùng **viền đồng-vàng trơn liền mạch không nét đứt** (`Resources/Survival/btn_ring_smooth.png` qua `SoulslikeHUDStyler.GetActionButtonRingSprite()`, không ảnh hưởng Story Mode), cỡ `88×88` (chỉ icon, không chữ), kéo thả & đổi cỡ/độ mờ được trong `MobileControlsLayoutEditor`. Nút `Btn_SurvivalBag` tự **chớp cam/đỏ** khi túi nặng (`>= 80%`) hoặc quá tải (`>= 100%`).
- **Thanh Lực Câu Cá Hardcore (Ném & Kéo Cá):** Toàn bộ thanh màu **Đỏ**, chỉ có **duy nhất 1 vùng Xanh Lá rộng đúng 5%** tự **di chuyển qua lại liên tục** cùng kim chạy. Áp dụng cho cả 2 pha:
  - **Ném cần:** Giữ nút Câu Cá → thả đúng lúc kim nằm trong vùng Xanh 5% mới ném trúng mặt hồ (thả vùng Đỏ là trượt ngay).
  - **Kéo cá khi cá cắn (`!`):** Hiện lại thanh lực Đỏ + vùng Xanh 5% di chuyển (cá càng to vùng xanh chạy càng nhanh) → bấm trúng vùng Xanh 5% mới giật được cá lên bờ, bấm trượt vùng Đỏ là tuột cá ngay!
- **Nhử mồi & Lộ nguyên màu thật:** Bóng cá gần phao nhất quay đầu bơi tới ngửi phao → rỉa nhẹ 1–3 nhịp (giật sớm sẽ làm cá sợ biến mất!) → cắn thật (phao chìm + `!` vàng + nút đỏ) → giật lên mới **lộ nguyên màu thật** và rớt đúng 1 trong 4 nhóm thịt/mỹ vị (**Phi Lê Cá**, **Xúc Tu**, **Thịt Sò Ốc**, **Mỹ Vị Hồ**).

### B3. Bàn Chế Tạo 3x3 Kéo-Thả, Lửa Trại Nấu Ăn, Độ Bền Công Cụ & Sổ Bách Khoa (`SurvivalCraftingSystem.cs`, `SurvivalStructurePlacer.cs`)
- **Chế tạo & Canh vị trí đặt (Ghost Preview):** Chế tạo **Bàn Chế Tạo** (`4 Gỗ`) từ **Sổ Công Thức** trong Túi Đồ, rồi bấm **`ĐẶT XUỐNG / PLACE`** để canh bóng mờ căn lưới `0.5m` (**Xanh = hợp lệ**, **Đỏ = vướng hồ nước/cây/đá/tường**, thanh `ĐẶT / HỦY` ở đáy màn hình).
- **QUY TẮC COLLIDER & CHIỀU SÂU CÔNG TRÌNH ĐẶT RA THẾ GIỚI (BẮT BUỘC):** Mọi vật thể/công trình đặt ra bản đồ (`Bàn Chế Tạo`, `Lửa Trại`, rương, tường...) **BẮT BUỘC** đặt `sortingOrder = AutoDepthSort.GetSortingOrderForY(worldY)` VÀ căn `BoxCollider2D` phủ đủ toàn bộ diện tích thân/chân vật thể để tuyệt đối **KHÔNG xảy ra hiện tượng nhân vật nhìn như đang leo lên trên mặt vật phẩm**!
- **QUY TẮC PHÁ VỠ CÔNG TRÌNH & HOÀN TRẢ NGUYÊN LIỆU:** Đánh 3 nhát bằng Attack để phá vỡ công trình đã đặt:
  - **Bàn Chế Tạo & Lửa Trại:** Hoàn trả **100%** vật phẩm mang về túi.
  - **Mọi công trình chế tạo khác sau này:** Chỉ hoàn trả **50% nguyên liệu chế tạo ban đầu** (làm tròn xuống).
- **Lửa Trại — Tự Đánh Lửa Ma Sát, Nấu Ăn Riêng Từng Món, Bị Bỏng & Tắt Khi Mưa:** Lửa Trại mới chế tạo & mới đặt ra ở **trạng thái TẮT (`out`)**. Muốn nhóm lửa: mở Lửa Trại bấm **`CHO CỦI (1 GỖ)`** → **chém 1 nhát bằng Attack vào bếp để tạo lực ma sát đánh lửa bùng cháy** (`campfire_lit_anim.png` 8 frame)! Đặt tối đa 4 miếng Thịt/Cá/Xúc Tu/Sò Ốc sống lên lửa nướng (`3.5s`) — **chín xong tự quăng đúng món chín tương ứng (`Thịt Nướng`, `Cá Nướng`, `Xúc Tu Nướng`, `Sò Ốc Nướng`) ra xung quanh**, còn `Xiên Nướng` chế riêng ở Bàn 3x3. **Ăn đồ sống bị ngộ độc `-12..-15 HP`.** **Dẫm lên lửa đang cháy bị BỊ BỎNG (`-6 HP / 0.85s`)!** Mưa ~`5.5s` làm tắt lửa (`campfire_out_anim.png` 8 frame); đập 3 nhát thu hồi 100% Lửa Trại + đồ đang nướng dở (mọi `SurvivalLootDrop` tự chuẩn hóa về `0.62m` + quầng sáng vàng `1.25m`).
- **Không chế tạo Cần Câu / KHÔNG gắn công cụ cầm tay rời:**
  - Chặt cây & đập đá sử dụng trực tiếp **đòn vung kiếm gốc** của từng tướng; câu cá dùng trực tiếp khi đứng gần mép nước (đã bỏ công thức chế tạo Cần Câu Vàng khỏi Bàn 3x3, Sổ Tay & Túi Đồ). Bàn Chế Tạo dùng vĩnh viễn.
- **Túi Đồ & Sổ Tay Sinh Tồn FULL MÀN HÌNH + KHÔNG DÙNG KÝ TỰ TOFU:**
  - Cả **Túi Đồ (`SURVIVAL BAG`)** (lưới `5×3` rộng rãi bên trái + bảng chi tiết gắn cố định bên phải) và **Sổ Tay Sinh Tồn Mở 2 Trang (`SURVIVAL FIELD GUIDE`)** đều mở **Full màn hình** có nền tối phủ kín HUD chiến đấu phía sau, không đè chữ/nút.
  - **Sổ Tay Sinh Tồn Mở 2 Trang (`Survival Field Guide`):** Dùng bộ `Humble Gift - Paper UI System` (`Resources/Survival/Book/`), có **bìa gỗ/da, bóng gáy sách, 3 thẻ Bookmark** (*Chế Tạo / Món Chín / Tài Nguyên*), nút **`< TRƯỚC / SAU >`** (dùng ký tự ASCII `<`, `>`, `-`, **tuyệt đối không dùng `◀`, `▶`, `→` dễ vỡ ô vuông Tofu**) và **animation lật trang qua gáy sách** — **mọi vật phẩm/công cụ mới thêm vào game sau này BẮT BUỘC đăng ký vào cuốn sách này!**

### C. Lên Cấp, Tử Trận & Lưu Thế Giới (`SurvivalWorldSaveManager.cs`)
- **Lên cấp không chọn Lõi, không VFX/SFX ồn ào:** Tự động cộng thẳng chỉ số cơ bản (`+18 HP`, `+4 ATK`, `+3% Tốc chạy`, `+4% Tốc đánh`) và lưu ngay lập tức.
- **Tử trận kiểu Minecraft:** Rớt **Túi Đồ phát sáng (`SurvivalDeathBag`)** chứa 100% vật phẩm đang mang ngay tại chỗ chết, **reset Cấp độ về 1** (cày lại từ đầu), hồi sinh ngay tại điểm xuất phát (đầy Máu & 100% Độ No). Chạy lại chỗ chết chạm vào túi sẽ thu hồi đủ 100% đồ!
- **Lưu ngay tức thì:** Gọi `SaveWorldState()` ngay sau mỗi lần nhặt/dùng/vứt đồ, lên cấp, tử trận, và mỗi 15s (KHÔNG ghi đè ở `OnDestroy` để tránh race condition khi thoát Play Mode).

### D. Chu Kỳ Ngày & Đêm + Thời Tiết Mưa Động (`SurvivalDayNightCycle.cs`)
- 4 pha (**Bình Minh → Ban Ngày → Hoàng Hôn → Ban Đêm**, **`1800s` = 30 phút / ngày**) dùng đồng hồ tròn từ bộ **Paper UI System** (`Resources/Survival/Clock/`).
- **Ban đêm tối sâu đồng đều cả Map lẫn nút HUD (`alpha = 0.92`, `SurvivalAtmosphere_Canvas = 26` khi chơi / `-50` khi mở Modal):** Khi đêm xuống, toàn bộ map và mọi nút UI/HUD (HP, Độ No, Túi Đồ, Cần Câu, Attack/Dash/Skill, Đồng Hồ) đều dịu tối đồng đều không chói mắt; khi mở Bag / Sổ Tay / Crafting / Settings / Map thì màn tối tự lùi xuống dưới để bảng chữ sáng rõ 100%. Khi đứng gần **Lửa Trại đang cháy (`< 9.5m`)**, màn tối tự dịu đi để ánh lửa soi rõ đường.
- **Thời tiết Mưa động & Sấm Sét (`SurvivalRainLightningSystem.cs`, 60 FPS Android):** Luân phiên tự nhiên giữa Trời Quang (`160–320s`) và Mưa Rào (`90–180s`). **TRONG HANG (`SurvivalIndoorDoorPortal.IsPlayerIndoors`) TUYỆT ĐỐI KHÔNG CÓ MƯA VÀ KHÔNG CÓ SẤM SÉT!** Ngoài trời khi mưa: mỗi `6.5–13.5s` xuất hiện vòng cảnh báo `1.05s` rồi giáng tia sét `vfx_lightning_strike` + `vfx_thunderclap` kèm 2 nhịp chớp trời & vết cháy đen trên đất (tự mờ sau 25s). Sét đánh trúng Player/Quái gây **Sát Thương Chuẩn bỏ qua 100% giáp/khiên/bảo hộ** (`TakeTrueDamageIgnoreAll`), đánh trúng Cây/Đá/Bàn Chế Tạo/Lửa Trại sẽ **phá vỡ ngay lập tức**.
- **Hệ Thống Chỉ Số Sinh Tồn Nâng Cao — 4 Mùa, Mặt Trăng, Nhiệt Độ, Độ Ướt & Lý Trí (`SurvivalStatusSystem.cs`, 4 Hz 60 FPS Android):**
  - **4 Mùa (`3 ngày / mùa`):** Xuân (mưa & sét nhiều), Hạ (nóng `43C`, dễ say nắng `> 42C` → lội hồ hạ nhiệt), Thu (ôn hòa), Đông (lạnh `-8C`, mưa đổi thành **Tuyết rơi** không sét, cần giữ Lửa Trại).
  - **Chu kỳ Mặt Trăng (`8 ngày / vòng`):** Đêm **Trăng Tròn** (Ngày 4, 12...) sáng nhẹ hơn (`alpha = 0.80`) & hồi nhẹ Lý Trí; đêm **Trăng Máu** (Ngày 8, 16...) phủ sắc đỏ thẫm (`alpha = 0.88`) & tụt Lý Trí nhanh hơn.
  - **3 ô mini gọn dưới Thanh Độ No (`SurvivalStatus_Canvas = 24`):** Thân Nhiệt (`°C`: cóng `< 5C` / say nắng `> 42C` trừ máu), Độ Ướt (`%`: tăng khi mưa/bơi, hong khô cạnh Lửa Trại, ướt tăng `+25%` sát thương sét), Lý Trí (`%`: tụt khi đêm tối/hang/đói/ướt, hồi bên Lửa Trại hoặc ăn món chín `+18%`, `< 20%` hiện viền tím ảo giác).
  - Lưu chung trong `survival_world_save.json` (tương thích ngược save cũ) và reset an toàn khi hồi sinh.

### E. Vùng Quái Sống, Boss Vệ Thần Đá & Tương Tác Môi Trường (`SurvivalMonsterZone.cs`, `SurvivalCreatureAI.cs`, `SurvivalBossGolem.cs`)
- Quái sống theo **Lãnh Địa** (Gobu: `gobu_walk` + `gobu_hurt`; Goru: `goru_walk`), ngủ đông `0% CPU` khi cách Player >50m, tự quay về tổ nếu Player chạy thoát.
- **Boss Sinh Tồn — Vệ Thần Đá Tinh Thể Xanh (`SurvivalBossGolem.cs`):**
  - Đấu trường cổ ngữ xanh lam tại góc Đông Bắc `(176, 288)` (`R = 12.5m`, tự dọn cây/đá), ngủ đông `0% CPU` khi xa >32m; bước vào đấu trường bật **Thanh Máu Boss Soulslike** (`100,000 HP`, cỡ `1.45×` + Collider tương xứng, Super Armor không bị giật lùi) + `bgm_survival_action`.
  - **3 kỹ năng VFX thật từ `pvfx-foundry` + Phase 2 Nổi Giận (`< 50% HP`):** Trọng Quyền Nghiền Đá (`85/115 DMG` + cột phun thẳng đứng + **Stun 1.15s** + sóng 360° `70 DMG` ở Phase 2), Địa Chấn Tinh Thể (`3→5` tia `vfx_ice_shard_flight/impact`, `68/88 DMG`), Cột Phun AoE (`4→6` vòng `vfx_aoe_warn_cyan` → `vfx_water_geyser` trồi thẳng đứng, `78/98 DMG` + **Stun 1.15s**).
  - **QUY TẮC HIỆU ỨNG CHOÁNG (`Stun`, BẮT BUỘC):** Khi Player bị Choáng (`SurvivalBossGolem.IsPlayerStunned == true`), **BẮT BUỘC khóa 100% di chuyển, Dash, Đánh Thường và mọi Kỹ Năng (`MobileActionButton`, `PlayerController`, `PlayerCombat`)**, kèm vòng sao `vfx_stun_stars` xoay trên đầu + chữ `CHOÁNG! / STUNNED!`.
  - Hạ gục rớt **16–20 Đá + 3–5 Tinh Thể Xanh (`StarCrystal`) + 120 EXP** + `bgm_survival_victory`, tự hồi sinh sau 2 ngày Sinh Tồn (hoặc 600s) khi Player ở xa >35m.
- Spawn & tuần tra luôn kiểm tra `Physics2D.OverlapCircleAll` để **không bao giờ đứng đè lên tường/đá/gốc cây**.
- Quái đi ngang cỏ/nước/bậc thềm đều kích hoạt đầy đủ hiệu ứng rẽ cỏ (`FloraBatchManager`), sóng nước (`InteractivePixelWater2D`), và bụi bậc thềm (`TilemapStairStepFX`).

### F. Hệ Thống Nhiệm Vụ Sinh Tồn (`SurvivalQuestManager.cs`, `SurvivalQuestEvents.cs`, `SurvivalQuestTrackerHUD.cs`)
- **Hướng sự kiện 100% (0 `Update()` polling):** Mọi mục tiêu được đếm tại **đúng nguồn phát sinh** qua `SurvivalQuestEvents.Raise(...)` (cây đổ, đá vỡ, cá kéo lên, chế tạo, đặt công trình, nhóm lửa, nướng chín, ăn món chín, hạ Gobu/Goru/Boss) — **KHÔNG đếm khi nhặt đồ** để tránh lách luật vứt/nhặt lại hoặc nhặt túi chết.
- **QUY TẮC MỞ RỘNG (BẮT BUỘC):** Mọi cơ chế gameplay Sinh Tồn mới thêm vào sau này **BẮT BUỘC** gọi `SurvivalQuestEvents.Raise(...)` để có thể dùng làm nhiệm vụ.
- **2 lớp nhiệm vụ:**
  - **Hành Trình (`Journey`, 12 bước tuần tự):** dẫn người chơi mới qua toàn bộ vòng lặp sinh tồn (chặt cây → đập đá → Bàn Chế Tạo → Lửa Trại → câu cá → nướng & ăn → Gobu → Goru → Boss Đá).
  - **Hằng Ngày (`DailyPool`, 3 nhiệm vụ / ngày):** bốc tất định theo `DayNumber` (tải lại save cùng ngày ra đúng 3 nhiệm vụ cũ), reset mỗi **Bình Minh** (`SurvivalDayNightCycle.OnNewDay`). Nhiệm vụ đã xong nhưng chưa bấm `NHẬN` sẽ **tự động cộng thưởng** trước khi reset. Xong cả 3 có thưởng phụ (`+1 Tinh Thể Xanh + 30 EXP`).
- **Giữ tiến độ khi tử trận:** Khi Player chết, Cấp độ reset về 1 nhưng tiến độ Nhiệm Vụ **được giữ nguyên** và lưu trong `survival_world_save.json` (`quests`).
- **Giao diện:** **KHÔNG hiện thanh nhiệm vụ thường trực trên màn hình** để giữ HUD gọn sạch. Người chơi xem & nhận thưởng trong **Sổ Tay Sinh Tồn** (thẻ Bookmark thứ 4 **`NHIỆM VỤ / QUESTS`**). Khi hoàn thành nhiệm vụ (hoặc sang Bình Minh có nhiệm vụ hằng ngày mới), `SurvivalQuest_Canvas` (`sortingOrder = 21`) tự hiện 1 dòng thông báo song ngữ linh hoạt VI/EN rồi mờ dần tự ẩn (chạm vào lúc đang hiện sẽ mở thẳng Sổ Tay). Bake sẵn vào `Map4_CrimsonLair.unity` qua `Tools/Vaelstrider/Survival/Bake Quest System Into Map4`.

### G. Hệ Thống Xây Nhà Dựng Sẵn & Sửa Nhà (`SurvivalHouseBlueprints.cs`, `SurvivalHouseBuilder.cs`, `SurvivalBuildingGrid.cs`, `SurvivalBuildModeUI.cs`, `SurvivalBed.cs`, `SurvivalStorageChest.cs`, `SurvivalBloodMoonRaid.cs`)
- **6 mẫu nhà dựng sẵn trong Sổ Tay Sinh Tồn (không nút nổi HUD, xây được ở mọi vùng đất trống):** Mở **Sổ Tay Sinh Tồn** → thẻ Bookmark thứ 5 **`XÂY NHÀ / BUILD`** → bấm **`XÂY NHÀ`** trên 1 trong 6 mẫu: **Chòi Gỗ `5×5`** (`22 Gỗ + 2 Đá`, `4s`), **Tháp Đá `4×4`** (`10 Gỗ + 18 Đá`, `3.5s`), **Nhà Kho `7×5`** (`30 Gỗ + 4 Đá`, `5s`, 3 Rương), **Nhà Gỗ Lớn `7×6`** (`38 Gỗ + 5 Đá`, `6s`), **Pháo Đài Đá `6×6`** (`18 Gỗ + 36 Đá`, `8s`), **Biệt Thự Đá `8×7`** (`32 Gỗ + 56 Đá`, `10s`, 2 Cửa + 3 Rương).
- **Thi công theo thời gian thực:** Canh khung mặt bằng Xanh/Đỏ → bấm **XÂY** → ngôi nhà tự động dựng từng lớp (Nền → Tường → Cửa/Giường/Rương → Mái) trong `3.5s–10s` kèm thanh tiến độ ngay trên công trường!
- **Sửa từng phần bị hư hại (`SỬA NHÀ`):** Khi tường/cửa/mái/nền bị quái đêm Trăng Máu hoặc sét làm hư hại/phá vỡ, đứng gần nhà bấm nút **SỬA** để chỉ tốn nguyên liệu tương ứng với đúng các phần hỏng/vỡ và khôi phục lại 100% nguyên vẹn!
- **Phòng kín, Mái tự ẩn & Shelter:** Mái (`sortingOrder = 15500`) tự mờ alpha về `0` trong `0.25s` khi bước vào trong; Cửa tự mở cho Player & chặn quái; trong nhà tránh mưa/tuyết/sét, điều hòa nhiệt độ về gần `18°C`, hồi Lý Trí `+0.9/s`. Giường đặt điểm hồi sinh & ngủ qua đêm (`+40% HP`, `-20% Độ No`, chặn khi có quái trong `12m`); Rương chứa 20 loại vật phẩm không cân nặng, an toàn khi chết.
- **Lưu & Sổ Tay & Scene Baker:** Lưu `buildPieces`, `builtHouses`, `hasBedSpawn`, `bedCellX/Y` trong `survival_world_save.json` (tương thích ngược); có thẻ Bookmark thứ 5 **`XÂY NHÀ / BUILD`** trong Sổ Tay; hiển thị hư hại bên ngoài nhà (rung lắc, 3 cấp vết nứt, khói, thanh độ bền, sập nhà khi 0%).

### H. Tuyết Mùa Đông, Rãnh Tuyết Sâu, Hồ Đóng Băng & Ánh Nắng Đổ Bóng (`SurvivalWinterSnowSystem.cs`, `SurvivalSunShadowSystem.cs`, `InteractivePixelWater2D.cs`)
- **Tuyết Mùa Đông & Rãnh Tuyết Sâu (kiểu *thirteenautumns*, 100% Object Pool 0 GC alloc):**
  - Mùa Đông luôn có bông tuyết pixel-art rơi chéo kèm vệt gió tuyết thổi ngang (`WindStreak`), tuyết phủ dần mặt đất từ `0% → 100%` (lớp phủ nằm ở `sortingOrder = -475` dưới mặt hồ `-465`), vòng tan tuyết quanh Lửa Trại, Hoa mờ dần dưới tuyết, chặt cây rơi bụi tuyết từ tán, và tường/đá phủ sương giá.
  - Player & Quái vật để lại **rãnh tuyết sâu nối liền có gờ tuyết đùn trắng 2 bên** + tung bụi tuyết khi bước, đồng thời giảm nhẹ `-10%` tốc độ khi lội tuyết dày (`>= 60%`).
- **QUY TẮC BẮT BUỘC KHI PHỦ TUYẾT LÊN MÁI NHÀ (`roof_snow_*.png`):**
  - Lớp tuyết mái nhà **CHỈ ĐƯỢC PHÉP phủ đúng bề mặt 2 cánh mái dốc chính & thanh sống nóc mái** (cắt chính xác theo dải chữ V mái dốc `[slopeTopY(x) .. slopeTopY(x) + roofThickness]` từ sprite `roof_*.png` gốc, giữ nguyên đường viền đen outline pixel-art).
  - **TUYỆT ĐỐI KHÔNG** để tuyết lem xuống **tường mặt tiền, cửa sổ, cửa ra vào, gầm mái tam giác dưới hiên, mái hiên nhỏ trên cửa, hay thân/miệng ống khói**, và **KHÔNG** vẽ viền răng cưa/tam giác nhân tạo ở mép dưới mái!
  - Mọi sprite `roof_snow_*.png` sau khi tạo **PHẢI kiểm tra trực quan** để chắc chắn 100% chỉ phủ đúng phần mái.
- **Hồ Đóng Băng Dần & Trượt Băng (`InteractivePixelWater2D.cs`, 0 lag):**
  - Mặt hồ đóng băng dần từ bờ nông vào lòng hồ sâu theo `depthMap` (`LakeFreezeProgress: 0% → 100%`) và tan ngược từ giữa hồ ra bờ vào mùa Xuân. Khi đóng băng `100%`, tắt hẳn mô phỏng sóng CPU (`0%` tải).
  - Player & Quái đi thoải mái trên phần đã đóng băng kèm vật lý trượt băng theo quán tính (`+15..18%` tốc độ, giảm lực bám cua rộng); nếu đi vượt qua mép băng ra vùng nước giữa hồ chưa kịp đóng băng vẫn rơi xuống bơi bình thường.
- **Ánh Nắng & Đổ Bóng Động (`SurvivalSunShadowSystem.cs`):**
  - **KHÔNG vẽ đĩa tròn Mặt Trời trên UI** — chỉ dùng luồng ánh nắng mềm (`SunlightWash`) chuyển từ Đông (phải) → Trưa → Tây (trái).
  - Bóng đổ và dấu chân Player **BẮT BUỘC căn theo tọa độ đế giày thật** (`bounds.min.y + bounds.size.y * 0.275f`, khớp `InteractivePixelWater2D`), tuyệt đối không trừ cố định `transform.position.y` gây cảm giác nhân vật đang bay.

---

## 4. QUY TẮC UI MOBILE-FIRST, SONG NGỮ VI/EN & HIỆU NĂNG ANDROID 60 FPS
- **Song ngữ linh hoạt 100% (`LocalizationManager`):** Mọi chữ hiển thị trên UI/Popup của Chế Độ Sinh Tồn (Đồng hồ Ngày/Đêm/Mưa, Túi Đồ, tên & mô tả vật phẩm, Thanh Lực Ném & thông báo Câu Cá, Minimap, Bản Đồ Toàn Cảnh, Tùy Chỉnh Nút) **BẮT BUỘC** dùng `LocalizationManager.T(vi, en)` và đăng ký `LocalizationManager.OnLanguageChanged` để đổi **Việt ↔ Anh tức thì** ngay trong trận khi chỉnh ở Settings.
- **Tuyệt đối không hiển thị ký tự phím tắt bàn phím** (`(E)`, `(B)`, `[Tab]`) trên bất kỳ nút UI nào.
- **Ẩn sạch UI Story không thuộc Sinh Tồn:** Không hiện `MatchTimerUI`, `ShardsCounter`, `AugmentHUDBar`, `PlayerSkyEntranceFX`, `PlayerLevelUpFX`, hay khung toast đen `+1`.
- **Sorting Order chuẩn:** `SurvivalDayNight_Canvas = 20`, `SurvivalQuest_Canvas = 21`, `SurvivalFish_Canvas = 22`, `SurvivalPaperUI_Canvas = 25`, `SurvivalAtmosphere_Canvas = 26` (tự hạ `-50` khi mở Modal), và **tự động tắt Canvas** khi `SettingsUI` hoặc `FullscreenMapUI` đang mở.
- **Dịch Chuyển Nhanh trên Bản Đồ Toàn Cảnh (`FullscreenMapUI.cs`, Mobile-First, chỉ riêng Sinh Tồn):**
  - Mở **Bản Đồ Toàn Cảnh** (bấm vào Minimap): hiện sẵn các điểm đánh dấu **NHÀ**, **BOSS ĐÁ `(176, 288)`**, **LỬA TRẠI**, và **BÀN CHẾ TẠO**.
  - **Chạm 1 ngón vào bất kỳ đâu trên bản đồ** (không kích nhầm khi kéo lia bản đồ) HOẶC bấm nút chọn nhanh ở góc dưới trái (**`VỀ NHÀ`**, **`BOSS ĐÁ`**, **`LỬA TRẠI`**) → hiện thanh xác nhận lớn **`DỊCH CHUYỂN / TELEPORT`** ở góc dưới phải (tự quét điểm đáp an toàn tránh cây/đá/tường/nước sâu + tự lưu vị trí).
- **QUY TẮC CHỐNG KẸT TƯỜNG TUYỆT ĐỐI (BẮT BUỘC — `SurvivalAntiWallStuckGuard.cs`):** Bất kể người chơi cố ý hay vô tình bị lọt/kẹt vào tường, cột, đá, gốc cây hay viền tường bao ngoài (do Dash, Dịch Chuyển Bản Đồ, kỹ năng đẩy lùi hay tải Save), hệ thống **BẮT BUỘC phát hiện tức thì (12.5 Hz) và đẩy ngay Player ra ô trống gần nhất** (kiểm tra trực tiếp cả Tilemap `Tuong/BacThem_Thanh/Da/Cay_Goc/RuinNW_InteriorWall` lẫn Collider vì `CompositeCollider2D` Outlines bị rỗng ở giữa tường dày).
- **Tối Ưu Máy Android Yếu — 3 Mức Đồ Họa & 30/60 FPS (`SurvivalPerformanceProfile.cs` + `SettingsUI.cs`):**
  - Tự nhận diện máy Android yếu ở lần chạy đầu (`RAM <= 4GB` hoặc `CPU <= 4 nhân` → mặc định `Thấp / 30 FPS`; máy tầm trung `RAM <= 6GB` → `Trung Bình / 60 FPS`; PC/Flagship → `Cao / 60 FPS`) và cho người chơi đổi trực tiếp trong **Cài Đặt (`ĐỒ HỌA: THẤP / TRUNG BÌNH / CAO` & `KHUNG HÌNH: 30 / 60 FPS`)**.
  - Khi ở mức **Thấp**: `URP.renderScale = 0.65`, `Time.fixedDeltaTime = 0.030s` (chỉ trong Sinh Tồn), mặt hồ `InteractivePixelWater2D` vẽ tĩnh 1 lần (**0% CPU** nhưng giữ nguyên lội nước & câu cá), tắt rung hoa (`FloraBatchManager`), tắt hạt mưa (`SurvivalDayNightCycle`), rút ngắn bán kính đánh thức `SurvivalMonsterZone` (`28m`) và `SurvivalLakeEcosystem` (`18m`).
  - **Audio Streaming bắt buộc:** Toàn bộ 6 file `bgm_survival_*.mp3` trong `Assets/Resources/Audio/Music/` đặt `loadType: 2` (`Streaming`, `quality: 0.7`) để giảm ~130–150MB RAM trên Android.
- **100% TỰ ĐỘNG HÓA — KHÔNG BẮT NGƯỜI DÙNG CHẠY MENU THỦ CÔNG (`Tools → ... → Bake ...`):**
  - **TUYỆT ĐỐI KHÔNG** yêu cầu người dùng phải tự bấm các menu `Tools/Vaelstrider/.../Bake...` hay tự Reimport/Setup bằng tay trong Unity Editor.
  - Mọi cấu hình import sprite (`FilterMode.Point`, `Uncompressed`, `Clamp`, không mipmap) **BẮT BUỘC** tự động hóa bằng `AssetPostprocessor` (tự áp ngay khi file ảnh xuất hiện).
  - Mọi hệ thống/UI mới phải tự động sẵn sàng ngay khi Unity biên dịch xong (`[InitializeOnLoad]` hoặc tự đồng bộ `EnsureInstance()` an toàn), để người dùng **chỉ việc bấm Play là chạy ngay 100%**!
- **100% `Resources.Load` ở Runtime:** Toàn bộ sprite/shader/audio sinh tồn nằm trong `Assets/Resources/Survival/`, `Assets/Resources/Enemies/Survival/`, `Assets/Resources/Shaders/`, và bộ 6 nhạc nền động (`Streaming`) trong `Assets/Resources/Audio/Music/`:
  - `bgm_survival_ambient.mp3` (`Light Ambient 1 (Loop)` — khám phá bình thường)
  - `bgm_survival_action.mp3` (`Action 1 (Loop)` — khi giao chiến với quái ngoài trời)
  - `bgm_survival_cave_action.mp3` (`Action 5 (Loop)` — nhạc chiến đấu riêng trong Hang Ngầm Sinh Tồn, ưu tiên cao hơn nhạc ngoài trời)
  - `bgm_survival_victory.mp3` (`Victory.mp3` — khi vừa chiến thắng hạ gục xong bầy quái / vượt hang / hoàn thành Nhiệm Vụ Sinh Tồn, sau đó dịu lại về nhạc nền hiện tại)
  - `bgm_survival_death.mp3` (`Death.mp3` — khi Player tử trận)
  - `bgm_survival_bag.mp3` (`Strange.mp3` — khi mở Túi Đồ `TÚI ĐỒ`, đóng túi tự trả lại nhạc hiện tại)
  - **0 lệnh `AssetDatabase`** trong runtime code.
