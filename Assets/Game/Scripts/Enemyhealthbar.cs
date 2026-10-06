using UnityEngine;
using UnityEngine.UI;

/// <summary>Kapan health bar musuh ditampilkan.</summary>
public enum HealthBarMode
{
    Always,        // selalu tampil selama musuh hidup dan berada dalam jarak pandang
    WhenDamaged    // muncul saat musuh terkena damage, lalu menghilang setelah beberapa detik
}

/// <summary>
/// Health bar yang melayang di atas kepala musuh. Pasang di GameObject musuh yang sama
/// dengan komponen Health dan EnemyAI (cukup Add Component, tidak perlu membuat Canvas
/// atau prefab apa pun: bar dibuat otomatis lewat kode saat Play).
///
/// Cara kerja:
///   - Membaca HP dari komponen Health. Perubahan HP dideteksi sendiri tiap frame,
///     jadi tidak perlu menyambung event apa pun di Inspector.
///   - Bar dibuat sebagai Canvas World Space terpisah (bukan anak musuh), supaya skala
///     dan rotasi musuh tidak memelintir bar. Posisinya mengikuti kepala musuh dan
///     selalu menghadap kamera (billboard).
///   - Tinggi bar di atas musuh dihitung otomatis dari ukuran model-nya.
///   - Bagian bar: bingkai gelap, latar, bar tertinggal berwarna kuning (menunjukkan
///     jumlah HP yang baru hilang, gaya Souls), dan bar HP berwarna merah.
///   - Saat musuh mati, bar memudar dan hilang.
///
/// Butuh package "Unity UI" (uGUI). Package ini sudah ada secara default di project Unity 6.
/// </summary>
[RequireComponent(typeof(Health))]
[DisallowMultipleComponent]
public class EnemyHealthBar : MonoBehaviour
{
    /// <summary>Resolusi internal canvas: 100 piksel = 1 meter dunia.</summary>
    private const float PixelsPerMeter = 100f;

    // ============================================================
    //  UKURAN
    // ============================================================
    [Header("Ukuran")]
    [Tooltip("Lebar bar di dunia (meter). Musuh besar butuh bar yang lebih lebar.")]
    [SerializeField, Range(0.3f, 4f)] private float barWidth = 1.4f;

    [Tooltip("Tinggi bar di dunia (meter).")]
    [SerializeField, Range(0.03f, 0.5f)] private float barHeight = 0.12f;

    [Tooltip("Tebal bingkai gelap di sekeliling bar (meter). Isi 0 untuk tanpa bingkai.")]
    [SerializeField, Range(0f, 0.05f)] private float borderThickness = 0.015f;

    // ============================================================
    //  POSISI
    // ============================================================
    [Header("Posisi")]
    [Tooltip("Kalau true, tinggi bar dihitung otomatis dari bagian tertinggi model musuh.")]
    [SerializeField] private bool autoHeight = true;

    [Tooltip("Jarak tambahan di atas bagian tertinggi model (meter), dipakai saat Auto Height aktif.")]
    [SerializeField, Range(0f, 1.5f)] private float heightMargin = 0.35f;

    [Tooltip("Tinggi bar dari kaki musuh (meter), dipakai kalau Auto Height mati atau model tidak punya Renderer.")]
    [SerializeField, Range(0.5f, 8f)] private float manualHeight = 2.5f;

    // ============================================================
    //  TAMPILAN
    // ============================================================
    [Header("Kapan Tampil")]
    [Tooltip("Always = selalu tampil. WhenDamaged = muncul saat musuh terkena damage lalu menghilang sendiri.")]
    [SerializeField] private HealthBarMode mode = HealthBarMode.WhenDamaged;

    [Tooltip("Lama bar tetap tampil setelah damage terakhir (detik), dipakai pada mode WhenDamaged.")]
    [SerializeField, Range(0.5f, 20f)] private float visibleDuration = 4f;

    [Tooltip("Bar disembunyikan kalau kamera lebih jauh dari ini (meter).")]
    [SerializeField, Range(2f, 100f)] private float maxVisibleDistance = 25f;

    [Tooltip("Kecepatan bar memudar masuk dan keluar. Makin besar = makin cepat.")]
    [SerializeField, Range(1f, 20f)] private float fadeSpeed = 6f;

    [Tooltip("Kalau true, ukuran bar di layar dijaga agar tidak mengecil terlalu jauh saat musuh menjauh dari kamera.")]
    [SerializeField] private bool scaleWithDistance = false;

    [Tooltip("Jarak kamera (meter) di mana bar berukuran normal, dipakai kalau Scale With Distance aktif.")]
    [SerializeField, Range(2f, 30f)] private float referenceDistance = 8f;

    // ============================================================
    //  WARNA
    // ============================================================
    [Header("Warna")]
    [SerializeField] private Color frameColor = new Color(0f, 0f, 0f, 0.9f);
    [SerializeField] private Color backgroundColor = new Color(0.16f, 0.05f, 0.05f, 0.95f);
    [SerializeField] private Color fillColor = new Color(0.78f, 0.09f, 0.09f, 1f);
    [Tooltip("Warna bar tertinggal yang menunjukkan HP yang baru saja hilang.")]
    [SerializeField] private Color delayColor = new Color(1f, 0.82f, 0.35f, 1f);

    // ============================================================
    //  BAR TERTINGGAL
    // ============================================================
    [Header("Bar Tertinggal (Damage Chip)")]
    [Tooltip("Jeda sebelum bar kuning mulai menyusut setelah terkena damage (detik).")]
    [SerializeField, Range(0f, 2f)] private float delayWait = 0.5f;

    [Tooltip("Kecepatan bar kuning menyusut menyusul bar merah (bagian bar per detik).")]
    [SerializeField, Range(0.1f, 3f)] private float delaySpeed = 0.8f;

    // ============================================================
    //  DEBUG
    // ============================================================
    [Header("Debug")]
    [Tooltip("Cetak pesan ke Console saat bar dibuat. Matikan setelah selesai debugging.")]
    [SerializeField] private bool logSetup = false;

    // ============================================================
    //  STATE
    // ============================================================
    private Health health;
    private EnemyAI enemyAI;                 // opsional, hanya untuk mengecek status mati
    private Camera cam;

    private GameObject barRoot;              // root bar (bukan anak musuh)
    private Canvas canvas;
    private CanvasGroup group;
    private RectTransform fillRect;          // bar HP merah
    private RectTransform delayRect;         // bar tertinggal kuning

    private float heightOffset;              // tinggi bar dari kaki musuh
    private float lastHealth;                // HP frame sebelumnya, untuk mendeteksi damage
    private float lastDamageTime = -999f;    // waktu damage terakhir
    private float delayHoldUntil;            // bar kuning ditahan sampai waktu ini
    private float delayValue = 1f;           // posisi bar kuning (0..1)
    private float alpha;                     // transparansi bar saat ini (0..1)

    // ============================================================
    //  UNITY LIFECYCLE
    // ============================================================
    private void Awake()
    {
        health = GetComponent<Health>();
        enemyAI = GetComponent<EnemyAI>();
    }

    private void Start()
    {
        // Dibuat di Start (bukan Awake) supaya Health sudah mengisi HP awalnya.
        BuildBar();

        lastHealth = health.CurrentHealth;
        delayValue = health.NormalizedHealth;
        alpha = mode == HealthBarMode.Always ? 1f : 0f;

        if (group != null) group.alpha = alpha;
        if (canvas != null) canvas.enabled = alpha > 0.001f;
    }

    private void OnEnable()
    {
        if (barRoot != null) barRoot.SetActive(true);
    }

    private void OnDisable()
    {
        if (barRoot != null) barRoot.SetActive(false);
    }

    private void OnDestroy()
    {
        // Bar bukan anak musuh, jadi harus dihapus manual saat musuh dihancurkan.
        if (barRoot != null) Destroy(barRoot);
    }

    private void LateUpdate()
    {
        if (barRoot == null || health == null) return;

        float dt = Time.deltaTime;

        DetectDamage();
        UpdateFill(dt);

        if (cam == null) cam = Camera.main;
        float cameraDistance = cam != null ? Vector3.Distance(cam.transform.position, transform.position) : 0f;

        // Fade masuk / keluar.
        alpha = Mathf.MoveTowards(alpha, ComputeTargetAlpha(cameraDistance), fadeSpeed * dt);
        group.alpha = alpha;
        canvas.enabled = alpha > 0.001f;   // canvas yang tak terlihat tidak perlu digambar

        if (!canvas.enabled) return;

        // Posisi di atas kepala + billboard menghadap kamera.
        barRoot.transform.position = transform.position + Vector3.up * heightOffset;
        if (cam != null) barRoot.transform.rotation = cam.transform.rotation;

        float scale = 1f / PixelsPerMeter;
        if (scaleWithDistance && cam != null)
            scale *= Mathf.Clamp(cameraDistance / referenceDistance, 0.7f, 2.5f);
        barRoot.transform.localScale = Vector3.one * scale;
    }

    // ============================================================
    //  MEMBANGUN BAR
    // ============================================================
    private void BuildBar()
    {
        heightOffset = ComputeHeightOffset();

        // Root terpisah dari musuh supaya skala / rotasi musuh tidak memelintir bar.
        barRoot = new GameObject("HealthBar_" + name);

        canvas = barRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;

        group = barRoot.AddComponent<CanvasGroup>();
        group.interactable = false;
        group.blocksRaycasts = false;

        RectTransform canvasRect = barRoot.GetComponent<RectTransform>();
        canvasRect.sizeDelta = new Vector2(barWidth * PixelsPerMeter, barHeight * PixelsPerMeter);
        barRoot.transform.localScale = Vector3.one / PixelsPerMeter;

        float border = borderThickness * PixelsPerMeter;

        // Urutan penambahan = urutan gambar (yang terakhir ada di paling depan).
        Image frame = CreateImage("Frame", frameColor);
        Stretch(frame.rectTransform, -border);

        Image background = CreateImage("Background", backgroundColor);
        Stretch(background.rectTransform, 0f);

        Image delay = CreateImage("Delay", delayColor);
        Stretch(delay.rectTransform, 0f);
        delayRect = delay.rectTransform;

        Image fill = CreateImage("Fill", fillColor);
        Stretch(fill.rectTransform, 0f);
        fillRect = fill.rectTransform;

        if (logSetup)
            Debug.Log("[EnemyHealthBar] Bar dibuat untuk '" + name + "', tinggi dari kaki: " + heightOffset.ToString("F2") + " m.", this);
    }

    /// <summary>Membuat satu Image polos (tanpa sprite) sebagai anak root bar.</summary>
    private Image CreateImage(string imageName, Color color)
    {
        GameObject go = new GameObject(imageName, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(barRoot.transform, false);

        Image image = go.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;   // bar tidak boleh menangkap klik
        return image;
    }

    /// <summary>Merentangkan RectTransform memenuhi induknya, dengan padding (negatif = keluar dari induk).</summary>
    private static void Stretch(RectTransform rect, float padding)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(padding, padding);
        rect.offsetMax = new Vector2(-padding, -padding);
    }

    /// <summary>Tinggi bar dari kaki musuh: dari bagian tertinggi semua Renderer model, atau nilai manual.</summary>
    private float ComputeHeightOffset()
    {
        if (!autoHeight) return manualHeight;

        bool found = false;
        float top = 0f;

        foreach (Renderer r in GetComponentsInChildren<Renderer>())
        {
            // Efek partikel, trail, dan garis tidak ikut dihitung sebagai tinggi badan.
            if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;

            float rendererTop = r.bounds.max.y;
            top = found ? Mathf.Max(top, rendererTop) : rendererTop;
            found = true;
        }

        if (!found) return manualHeight;

        return Mathf.Max(0.5f, top - transform.position.y + heightMargin);
    }

    // ============================================================
    //  UPDATE NILAI BAR
    // ============================================================
    /// <summary>Mendeteksi HP yang berkurang / bertambah dengan membandingkan dengan frame sebelumnya.</summary>
    private void DetectDamage()
    {
        float current = health.CurrentHealth;

        if (current < lastHealth - 0.0001f)
        {
            // Kena damage: tampilkan bar dan tahan bar kuning sebentar sebelum menyusut.
            lastDamageTime = Time.time;
            delayHoldUntil = Time.time + delayWait;
        }
        else if (current > lastHealth + 0.0001f)
        {
            // HP dipulihkan (mis. ResetHealth): bar kuning langsung ikut, tidak menyusut ke atas.
            delayValue = health.NormalizedHealth;
        }

        lastHealth = current;
    }

    private void UpdateFill(float dt)
    {
        // NormalizedDisplayedHealth sudah dihaluskan oleh Health, jadi bar merah tidak melompat.
        float fill = Mathf.Clamp01(health.NormalizedDisplayedHealth);

        if (delayValue < fill)
            delayValue = fill;                                              // HP naik: bar kuning ikut
        else if (Time.time >= delayHoldUntil)
            delayValue = Mathf.MoveTowards(delayValue, fill, delaySpeed * dt);   // HP turun: bar kuning menyusul pelan

        fillRect.anchorMax = new Vector2(fill, 1f);
        delayRect.anchorMax = new Vector2(Mathf.Clamp01(delayValue), 1f);
    }

    /// <summary>Transparansi yang dituju bar: 0 kalau mati / terlalu jauh / belum kena damage.</summary>
    private float ComputeTargetAlpha(float cameraDistance)
    {
        bool dead = health.IsDead || (enemyAI != null && enemyAI.IsDead);
        if (dead) return 0f;

        if (cameraDistance > maxVisibleDistance) return 0f;

        if (mode == HealthBarMode.Always) return 1f;

        return Time.time - lastDamageTime <= visibleDuration ? 1f : 0f;
    }

    // ============================================================
    //  MENU UJI (klik kanan judul komponen saat Play Mode)
    // ============================================================
    [ContextMenu("Test: Show Bar")]
    private void TestShowBar() { lastDamageTime = Time.time; }
}