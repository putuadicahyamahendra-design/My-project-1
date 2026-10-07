using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// HUD health bar pemain di pojok kiri atas layar, bergaya game Souls-like: ikon belah ketupat
/// di kiri, bar HP merah dengan ujung kanan miring, dan bar kuning yang menyusut pelan
/// untuk menunjukkan HP yang baru saja hilang.
///
/// Pasang di GameObject Player (yang punya komponen Health). Tidak perlu membuat Canvas atau
/// prefab: seluruh HUD dibuat otomatis lewat kode saat Play, dan membaca HP dari Health.
///
/// Cara kerja:
///   - HUD memakai Canvas Screen Space Overlay dengan CanvasScaler, jadi ukurannya konsisten
///     di semua resolusi layar. Semua ukuran di bawah dalam piksel pada layar 1920x1080.
///   - Perubahan HP dideteksi sendiri tiap frame, jadi tidak perlu menyambung event di Inspector.
///   - Saat terkena damage, bar merah berkedip putih sebentar, lalu bar kuning menyusut perlahan.
///
/// Di bawah bar HP ada bar stamina kuning (muncul kalau ada komponen Stamina di Player). Bar stamina
/// berubah warna saat pemain kehabisan tenaga dan berkedip merah saat sebuah aksi ditolak.
///
/// Catatan: panel debug PlayerMovement (Show Debug Info) digambar di kiri atas juga dan menutupi
/// HUD ini. Matikan Show Debug Info di PlayerMovement kalau bar tidak terlihat.
///
/// Butuh SlantedBarGraphic.cs (ada di project) dan package Unity UI (bawaan Unity 6).
/// </summary>
[DisallowMultipleComponent]
public class PlayerHealthBar : MonoBehaviour
{
    // ============================================================
    //  SUMBER HP
    // ============================================================
    [Header("Sumber HP")]
    [Tooltip("Komponen Health milik pemain. Kalau kosong, dicari otomatis di GameObject ini, lalu di objek PlayerMovement.")]
    [SerializeField] private Health target;

    // ============================================================
    //  POSISI
    // ============================================================
    [Header("Posisi di Layar")]
    [Tooltip("Jarak HUD dari tepi kiri layar (piksel pada layar 1920x1080).")]
    [SerializeField, Range(0f, 400f)] private float marginLeft = 48f;

    [Tooltip("Jarak HUD dari tepi atas layar (piksel pada layar 1920x1080).")]
    [SerializeField, Range(0f, 400f)] private float marginTop = 40f;

    // ============================================================
    //  UKURAN
    // ============================================================
    [Header("Ukuran Bar")]
    [Tooltip("Panjang bar HP (piksel pada layar 1920x1080).")]
    [SerializeField, Range(100f, 1200f)] private float barWidth = 520f;

    [Tooltip("Tinggi bar HP (piksel).")]
    [SerializeField, Range(6f, 60f)] private float barHeight = 20f;

    [Tooltip("Kemiringan ujung kanan bar (piksel). 0 = ujung tegak lurus.")]
    [SerializeField, Range(0f, 40f)] private float slant = 14f;

    [Tooltip("Tebal bingkai tipis di sekeliling bar (piksel). Isi 0 untuk tanpa bingkai.")]
    [SerializeField, Range(0f, 8f)] private float borderThickness = 2f;

    // ============================================================
    //  IKON
    // ============================================================
    [Header("Ikon Belah Ketupat")]
    [Tooltip("Tampilkan ikon belah ketupat di kiri bar.")]
    [SerializeField] private bool showIcon = true;

    [Tooltip("Ukuran ikon (piksel).")]
    [SerializeField, Range(20f, 120f)] private float iconSize = 46f;

    [Tooltip("Jarak antara ikon dan bar (piksel).")]
    [SerializeField, Range(0f, 60f)] private float iconGap = 14f;

    [Tooltip("Gambar opsional di tengah ikon (mis. lambang kelas). Kosongkan untuk memakai hiasan belah ketupat polos.")]
    [SerializeField] private Sprite iconSprite = null;

    // ============================================================
    //  WARNA
    // ============================================================
    [Header("Warna")]
    [SerializeField] private Color frameColor = new Color(0.78f, 0.78f, 0.82f, 0.95f);
    [SerializeField] private Color backgroundColor = new Color(0.10f, 0.03f, 0.03f, 0.92f);
    [SerializeField] private Color fillColor = new Color(0.80f, 0.07f, 0.07f, 1f);
    [Tooltip("Warna bar yang menunjukkan HP yang baru saja hilang.")]
    [SerializeField] private Color delayColor = new Color(0.98f, 0.80f, 0.30f, 1f);
    [Tooltip("Warna kilatan sesaat pada bar saat terkena damage.")]
    [SerializeField] private Color flashColor = new Color(1f, 0.85f, 0.85f, 1f);
    [Tooltip("Warna hiasan di tengah ikon belah ketupat (dipakai kalau Icon Sprite kosong).")]
    [SerializeField] private Color iconAccentColor = new Color(0.85f, 0.62f, 0.25f, 1f);

    // ============================================================
    //  BAR STAMINA
    // ============================================================
    [Header("Bar Stamina")]
    [Tooltip("Tampilkan bar stamina kuning di bawah bar HP. Hanya muncul kalau komponen Stamina ditemukan.")]
    [SerializeField] private bool showStaminaBar = true;

    [Tooltip("Komponen Stamina milik pemain. Kalau kosong, dicari otomatis di GameObject ini, lalu di objek PlayerMovement.")]
    [SerializeField] private Stamina staminaTarget;

    [Tooltip("Panjang bar stamina (piksel pada layar 1920x1080). Biasanya sedikit lebih pendek dari bar HP.")]
    [SerializeField, Range(100f, 1200f)] private float staminaBarWidth = 420f;

    [Tooltip("Tinggi bar stamina (piksel).")]
    [SerializeField, Range(4f, 40f)] private float staminaBarHeight = 12f;

    [Tooltip("Jarak antara bar HP dan bar stamina (piksel).")]
    [SerializeField, Range(0f, 30f)] private float staminaGap = 6f;

    [SerializeField] private Color staminaColor = new Color(0.93f, 0.74f, 0.20f, 1f);
    [SerializeField] private Color staminaBackgroundColor = new Color(0.10f, 0.08f, 0.03f, 0.92f);
    [Tooltip("Warna bar saat pemain kehabisan tenaga dan belum boleh beraksi lagi.")]
    [SerializeField] private Color staminaExhaustedColor = new Color(0.50f, 0.33f, 0.10f, 1f);
    [Tooltip("Warna kedipan bar saat sebuah aksi ditolak karena stamina kurang.")]
    [SerializeField] private Color staminaDeniedColor = new Color(0.90f, 0.20f, 0.15f, 1f);

    [Tooltip("Lama kedipan merah saat aksi ditolak (detik). 0 = tanpa kedipan.")]
    [SerializeField, Range(0f, 1f)] private float deniedFlashDuration = 0.25f;

    // ============================================================
    //  ANIMASI
    // ============================================================
    [Header("Animasi")]
    [Tooltip("Jeda sebelum bar kuning mulai menyusut setelah terkena damage (detik).")]
    [SerializeField, Range(0f, 2f)] private float delayWait = 0.5f;

    [Tooltip("Kecepatan bar kuning menyusut (bagian bar per detik).")]
    [SerializeField, Range(0.1f, 3f)] private float delaySpeed = 0.8f;

    [Tooltip("Lama kilatan putih pada bar saat terkena damage (detik). 0 = tanpa kilatan.")]
    [SerializeField, Range(0f, 0.5f)] private float flashDuration = 0.15f;

    // ============================================================
    //  CANVAS
    // ============================================================
    [Header("Canvas")]
    [Tooltip("Resolusi acuan untuk semua ukuran piksel di atas.")]
    [SerializeField] private Vector2 referenceResolution = new Vector2(1920f, 1080f);

    [Tooltip("Urutan gambar canvas. Naikkan kalau HUD lain menutupi bar ini.")]
    [SerializeField] private int sortingOrder = 100;

    // ============================================================
    //  DEBUG
    // ============================================================
    [Header("Debug")]
    [Tooltip("Cetak pesan ke Console saat HUD dibuat. Matikan setelah selesai debugging.")]
    [SerializeField] private bool logSetup = false;

    // ============================================================
    //  STATE
    // ============================================================
    private GameObject hudRoot;
    private SlantedBarGraphic fillBar;       // bar HP merah
    private SlantedBarGraphic delayBar;      // bar kuning (HP yang baru hilang)
    private SlantedBarGraphic staminaBar;    // bar stamina kuning-emas
    private Stamina stamina;                 // sumber stamina (opsional)

    private float lastHealth;                // HP frame sebelumnya, untuk mendeteksi damage
    private float delayValue = 1f;           // posisi bar kuning (0..1)
    private float delayHoldUntil;            // bar kuning ditahan sampai waktu ini
    private float flashTimer;                // sisa waktu kilatan

    // ============================================================
    //  UNITY LIFECYCLE
    // ============================================================
    private void Awake()
    {
        if (target == null) target = GetComponent<Health>();

        if (target == null)
        {
            PlayerMovement player = FindAnyObjectByType<PlayerMovement>();
            if (player != null) target = player.GetComponent<Health>();
        }

        if (target == null)
        {
            Debug.LogError("[PlayerHealthBar] Komponen Health pemain tidak ditemukan. " +
                           "Tambahkan Health ke GameObject Player, atau isi kolom 'Target' di Inspector.", this);
        }

        ResolveStamina();
    }

    /// <summary>Mencari komponen Stamina. Tidak wajib: tanpa Stamina, bar stamina tidak dibuat.</summary>
    private void ResolveStamina()
    {
        if (!showStaminaBar) return;

        stamina = staminaTarget;
        if (stamina == null) stamina = GetComponent<Stamina>();

        if (stamina == null)
        {
            PlayerMovement player = FindAnyObjectByType<PlayerMovement>();
            if (player != null) stamina = player.GetComponent<Stamina>();
        }
    }

    private void Start()
    {
        // Dibuat di Start (bukan Awake) supaya Health sudah mengisi HP awalnya.
        if (target == null) return;

        BuildHud();

        lastHealth = target.CurrentHealth;
        delayValue = target.NormalizedHealth;
        ApplyFill(target.NormalizedDisplayedHealth);
    }

    private void OnEnable()
    {
        if (hudRoot != null) hudRoot.SetActive(true);
    }

    private void OnDisable()
    {
        if (hudRoot != null) hudRoot.SetActive(false);
    }

    private void OnDestroy()
    {
        // HUD bukan anak Player, jadi harus dihapus manual saat komponen ini dihancurkan.
        if (hudRoot != null) Destroy(hudRoot);
    }

    private void LateUpdate()
    {
        if (hudRoot == null || target == null) return;

        float dt = Time.unscaledDeltaTime;   // HUD tetap bergerak walau timeScale = 0 (menu pause)

        DetectDamage();

        // NormalizedDisplayedHealth sudah dihaluskan oleh Health, jadi bar merah tidak melompat.
        float fill = Mathf.Clamp01(target.NormalizedDisplayedHealth);

        if (delayValue < fill)
            delayValue = fill;                                                   // HP naik: bar kuning ikut
        else if (Time.unscaledTime >= delayHoldUntil)
            delayValue = Mathf.MoveTowards(delayValue, fill, delaySpeed * dt);   // HP turun: bar kuning menyusul pelan

        ApplyFill(fill);

        // Kilatan putih sesaat saat terkena damage.
        flashTimer = Mathf.Max(0f, flashTimer - dt);
        float flash = flashDuration > 0f ? flashTimer / flashDuration : 0f;
        fillBar.color = Color.Lerp(fillColor, flashColor, flash);

        UpdateStaminaBar();
    }

    // ============================================================
    //  MEMBANGUN HUD
    // ============================================================
    private void BuildHud()
    {
        // Root terpisah dari Player: Canvas Screen Space Overlay tidak bergantung pada Transform induk.
        hudRoot = new GameObject("PlayerHUD_HealthBar");

        Canvas canvas = hudRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortingOrder;

        // Skala mengikuti resolusi layar, jadi ukuran HUD konsisten di layar kecil maupun besar.
        CanvasScaler scaler = hudRoot.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = referenceResolution;
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        // Panel jangkar di pojok kiri atas.
        float barX = showIcon ? iconSize + iconGap : 0f;
        bool hasStaminaBar = showStaminaBar && stamina != null;
        float staminaBlock = hasStaminaBar ? staminaGap + staminaBarHeight : 0f;
        float barsHeight = barHeight + staminaBlock;                       // tinggi bar HP + bar stamina
        float panelHeight = Mathf.Max(showIcon ? iconSize : 0f, barsHeight);
        float barsTop = (panelHeight - barsHeight) * 0.5f;                 // kedua bar dipusatkan terhadap ikon

        RectTransform panel = CreateRect("Panel", hudRoot.transform);
        panel.anchorMin = new Vector2(0f, 1f);
        panel.anchorMax = new Vector2(0f, 1f);
        panel.pivot = new Vector2(0f, 1f);
        panel.anchoredPosition = new Vector2(marginLeft, -marginTop);
        panel.sizeDelta = new Vector2(barX + barWidth, panelHeight);

        if (showIcon) BuildIcon(panel);

        // Bar HP: sejajar vertikal dengan tengah ikon.
        RectTransform bar = CreateRect("HealthBar", panel);
        bar.anchorMin = new Vector2(0f, 1f);
        bar.anchorMax = new Vector2(0f, 1f);
        bar.pivot = new Vector2(0f, 1f);
        bar.anchoredPosition = new Vector2(barX, -barsTop);
        bar.sizeDelta = new Vector2(barWidth, barHeight);

        // Urutan penambahan = urutan gambar (yang terakhir ada di paling depan).
        CreateBar("Frame", bar, frameColor, -borderThickness);
        CreateBar("Background", bar, backgroundColor, 0f);
        delayBar = CreateBar("Delay", bar, delayColor, 0f);
        fillBar = CreateBar("Fill", bar, fillColor, 0f);

        // Bar stamina di bawah bar HP, rata kiri dengan bar HP.
        if (hasStaminaBar)
        {
            RectTransform staminaRect = CreateRect("StaminaBar", panel);
            staminaRect.anchorMin = new Vector2(0f, 1f);
            staminaRect.anchorMax = new Vector2(0f, 1f);
            staminaRect.pivot = new Vector2(0f, 1f);
            staminaRect.anchoredPosition = new Vector2(barX, -(barsTop + barHeight + staminaGap));
            staminaRect.sizeDelta = new Vector2(staminaBarWidth, staminaBarHeight);

            // Kemiringan diskalakan mengikuti tinggi bar, supaya sudut miringnya sama dengan bar HP.
            float staminaSlant = barHeight > 0f ? slant * staminaBarHeight / barHeight : slant;

            CreateBar("Frame", staminaRect, frameColor, -borderThickness).Slant = staminaSlant;
            CreateBar("Background", staminaRect, staminaBackgroundColor, 0f).Slant = staminaSlant;
            staminaBar = CreateBar("Fill", staminaRect, staminaColor, 0f);
            staminaBar.Slant = staminaSlant;
        }

        if (logSetup)
            Debug.Log("[PlayerHealthBar] HUD dibuat untuk '" + target.name + "'.", this);
    }

    /// <summary>Ikon belah ketupat: persegi diputar 45 derajat, dengan bingkai, isi gelap, dan hiasan tengah.</summary>
    private void BuildIcon(RectTransform panel)
    {
        float side = iconSize / 1.4142f;   // diagonal belah ketupat = iconSize
        float border = Mathf.Max(borderThickness, 1.5f);

        RectTransform diamond = CreateRect("Diamond", panel);
        diamond.anchorMin = new Vector2(0f, 1f);
        diamond.anchorMax = new Vector2(0f, 1f);
        diamond.pivot = new Vector2(0.5f, 0.5f);
        diamond.anchoredPosition = new Vector2(iconSize * 0.5f, -iconSize * 0.5f);
        diamond.sizeDelta = new Vector2(side, side);
        diamond.localRotation = Quaternion.Euler(0f, 0f, 45f);

        // Bingkai luar.
        Image outer = diamond.gameObject.AddComponent<Image>();
        outer.color = frameColor;
        outer.raycastTarget = false;

        // Isi gelap.
        Image inner = CreateImage("Inner", diamond, backgroundColor);
        Stretch(inner.rectTransform, border);

        if (iconSprite == null)
        {
            // Hiasan kecil di tengah, ikut berputar bersama belah ketupat.
            Image accent = CreateImage("Accent", diamond, iconAccentColor);
            accent.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            accent.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            accent.rectTransform.sizeDelta = new Vector2(side * 0.38f, side * 0.38f);
        }
        else
        {
            // Sprite tidak ikut berputar: dibuat di panel, bukan di belah ketupat.
            RectTransform spriteRect = CreateRect("Sprite", panel);
            spriteRect.anchorMin = new Vector2(0f, 1f);
            spriteRect.anchorMax = new Vector2(0f, 1f);
            spriteRect.pivot = new Vector2(0.5f, 0.5f);
            spriteRect.anchoredPosition = new Vector2(iconSize * 0.5f, -iconSize * 0.5f);
            spriteRect.sizeDelta = new Vector2(iconSize * 0.6f, iconSize * 0.6f);

            Image sprite = spriteRect.gameObject.AddComponent<Image>();
            sprite.sprite = iconSprite;
            sprite.preserveAspect = true;
            sprite.raycastTarget = false;
        }
    }

    // ============================================================
    //  UTILITAS UI
    // ============================================================
    private RectTransform CreateRect(string objName, Transform parent)
    {
        GameObject go = new GameObject(objName, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return go.GetComponent<RectTransform>();
    }

    private Image CreateImage(string objName, Transform parent, Color color)
    {
        RectTransform rect = CreateRect(objName, parent);
        Image image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;   // HUD tidak boleh menangkap klik
        Stretch(rect, 0f);
        return image;
    }

    private SlantedBarGraphic CreateBar(string objName, Transform parent, Color color, float padding)
    {
        RectTransform rect = CreateRect(objName, parent);
        Stretch(rect, padding);

        SlantedBarGraphic graphic = rect.gameObject.AddComponent<SlantedBarGraphic>();
        graphic.color = color;
        graphic.raycastTarget = false;
        graphic.Slant = slant;
        graphic.FillAmount = 1f;
        return graphic;
    }

    /// <summary>Merentangkan RectTransform memenuhi induknya, dengan padding (negatif = keluar dari induk).</summary>
    private static void Stretch(RectTransform rect, float padding)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(padding, padding);
        rect.offsetMax = new Vector2(-padding, -padding);
    }

    // ============================================================
    //  UPDATE NILAI BAR
    // ============================================================
    /// <summary>Mendeteksi HP yang berkurang / bertambah dengan membandingkan dengan frame sebelumnya.</summary>
    private void DetectDamage()
    {
        float current = target.CurrentHealth;

        if (current < lastHealth - 0.0001f)
        {
            // Kena damage: tahan bar kuning sebentar sebelum menyusut, dan kedipkan bar merah.
            delayHoldUntil = Time.unscaledTime + delayWait;
            flashTimer = flashDuration;
        }
        else if (current > lastHealth + 0.0001f)
        {
            // HP dipulihkan (mis. ResetHealth): bar kuning langsung ikut, tidak menyusut ke atas.
            delayValue = target.NormalizedHealth;
        }

        lastHealth = current;
    }

    /// <summary>Mengisi bar stamina dan mengatur warnanya: normal, kehabisan tenaga, atau berkedip merah saat aksi ditolak.</summary>
    private void UpdateStaminaBar()
    {
        if (staminaBar == null || stamina == null) return;

        staminaBar.FillAmount = stamina.Normalized;

        Color baseColor = stamina.IsExhausted ? staminaExhaustedColor : staminaColor;

        float denied = 0f;
        if (deniedFlashDuration > 0f)
            denied = Mathf.Clamp01(1f - (Time.unscaledTime - stamina.LastDeniedTime) / deniedFlashDuration);

        staminaBar.color = Color.Lerp(baseColor, staminaDeniedColor, denied);
    }

    private void ApplyFill(float fill)
    {
        if (fillBar != null) fillBar.FillAmount = fill;
        if (delayBar != null) delayBar.FillAmount = Mathf.Clamp01(delayValue);
    }

    // ============================================================
    //  MENU UJI (klik kanan judul komponen saat Play Mode)
    // ============================================================
    [ContextMenu("Test: Take 20 Damage")]
    private void TestDamage()
    {
        if (target != null) target.TakeDamage(20f);
    }
}