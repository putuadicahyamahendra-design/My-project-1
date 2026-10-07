using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// Sistem stamina untuk pemain. Pasang di GameObject Player (bersama PlayerMovement dan Health).
/// PlayerMovement memakai komponen ini untuk menguras stamina saat menyerang, dodge, dan berlari.
///
/// Aturan (gaya Souls-like):
///   - Serangan dan dodge menguras stamina sekali di awal aksi (TryConsume).
///   - Berlari menguras stamina terus selama berlari dan bergerak (Drain).
///   - Aksi boleh dimulai selama stamina masih ada (lebih dari 0), walaupun biayanya lebih besar
///     dari sisa stamina. Nyalakan Require Full Cost kalau aksi harus punya stamina penuh sebesar biayanya.
///   - Setiap pengurasan menahan pemulihan sebentar (Regen Delay), lalu stamina pulih sendiri.
///   - Kalau stamina mencapai 0, pemain "kehabisan tenaga" (IsExhausted): tidak bisa menyerang,
///     dodge, atau berlari sampai stamina pulih melewati Exhausted Recover Threshold.
///
/// Semua angka bisa diatur di Inspector. HUD bar stamina ada di PlayerHealthBar (bar kuning
/// di bawah bar HP), dan membaca komponen ini secara otomatis.
/// </summary>
[DisallowMultipleComponent]
public class Stamina : MonoBehaviour
{
    // ============================================================
    //  STAMINA
    // ============================================================
    [Header("Stamina")]
    [Tooltip("Stamina maksimum.")]
    [SerializeField, Min(1f)] private float maxStamina = 100f;

    [Tooltip("Stamina saat ini. Diisi otomatis dari Max Stamina saat game dimulai.")]
    [SerializeField] private float currentStamina = 100f;

    // ============================================================
    //  PEMULIHAN
    // ============================================================
    [Header("Pemulihan")]
    [Tooltip("Kecepatan stamina pulih (poin per detik) setelah jeda pemulihan selesai.")]
    [SerializeField, Min(0f)] private float regenPerSecond = 35f;

    [Tooltip("Jeda setelah stamina terakhir terpakai sebelum pemulihan mulai (detik).")]
    [SerializeField, Range(0f, 3f)] private float regenDelay = 0.9f;

    [Tooltip("Jeda pemulihan yang lebih lama saat stamina baru saja habis (detik). Hukuman karena kehabisan tenaga.")]
    [SerializeField, Range(0f, 5f)] private float exhaustedRegenDelay = 1.5f;

    [Tooltip("Setelah kehabisan, stamina harus pulih sampai nilai ini sebelum aksi boleh dilakukan lagi. " +
             "Mencegah menekan serangan terus saat stamina nyaris 0.")]
    [SerializeField, Min(0f)] private float exhaustedRecoverThreshold = 20f;

    // ============================================================
    //  ATURAN
    // ============================================================
    [Header("Aturan")]
    [Tooltip("Kalau true, aksi hanya boleh dimulai jika stamina cukup menutupi seluruh biayanya. " +
             "Kalau false (gaya Souls), cukup stamina lebih dari 0, sisanya dianggap habis.")]
    [SerializeField] private bool requireFullCost = false;

    // ============================================================
    //  EVENT
    // ============================================================
    [Header("Event")]
    [Tooltip("Dipanggil tiap kali stamina berubah, dengan nilai stamina baru.")]
    [SerializeField] private UnityEvent<float> onChanged = new UnityEvent<float>();

    [Tooltip("Dipanggil sekali saat stamina mencapai 0. Isi dengan suara terengah atau efek layar.")]
    [SerializeField] private UnityEvent onExhausted = new UnityEvent();

    [Tooltip("Dipanggil sekali saat pemain pulih dari kehabisan tenaga dan boleh beraksi lagi.")]
    [SerializeField] private UnityEvent onRecovered = new UnityEvent();

    [Tooltip("Dipanggil saat sebuah aksi ditolak karena stamina tidak cukup. HUD memakainya untuk mengedipkan bar.")]
    [SerializeField] private UnityEvent onActionDenied = new UnityEvent();

    // ============================================================
    //  DEBUG
    // ============================================================
    [Header("Debug")]
    [Tooltip("Cetak pesan ke Console saat stamina terpakai atau aksi ditolak. Matikan setelah selesai debugging.")]
    [SerializeField] private bool logStamina = false;

    // ============================================================
    //  STATE
    // ============================================================
    private bool isExhausted;                 // true sejak stamina habis sampai pulih melewati threshold
    private float regenResumeAt;              // pemulihan baru mulai setelah Time.time melewati nilai ini
    private float lastDeniedTime = -999f;     // waktu (unscaled) aksi terakhir ditolak, untuk kedipan HUD

    // ============================================================
    //  UNITY LIFECYCLE
    // ============================================================
    private void Awake()
    {
        if (currentStamina <= 0f || currentStamina > maxStamina)
            currentStamina = maxStamina;
    }

    private void OnValidate()
    {
        maxStamina = Mathf.Max(1f, maxStamina);
        currentStamina = Mathf.Clamp(currentStamina, 0f, maxStamina);
        exhaustedRecoverThreshold = Mathf.Clamp(exhaustedRecoverThreshold, 0f, maxStamina);
    }

    private void Update()
    {
        // Pemulihan menunggu jeda setelah pengurasan terakhir.
        if (Time.time < regenResumeAt) return;
        if (currentStamina >= maxStamina) return;

        currentStamina = Mathf.Min(maxStamina, currentStamina + regenPerSecond * Time.deltaTime);

        // Pulih dari kehabisan tenaga setelah melewati threshold.
        if (isExhausted && currentStamina >= exhaustedRecoverThreshold)
        {
            isExhausted = false;
            if (logStamina) Debug.Log("[Stamina] " + name + " pulih dari kehabisan tenaga.", this);
            onRecovered.Invoke();
        }

        onChanged.Invoke(currentStamina);
    }

    // ============================================================
    //  API PUBLIK
    // ============================================================

    /// <summary>
    /// Mencoba memakai stamina untuk satu aksi sekaligus (serangan, dodge). Mengembalikan true kalau
    /// aksi boleh dilakukan, dan stamina langsung dikurangi. Mengembalikan false kalau ditolak.
    /// </summary>
    public bool TryConsume(float amount)
    {
        if (amount <= 0f) return true;

        bool allowed = !isExhausted &&
                       (requireFullCost ? currentStamina >= amount : currentStamina > 0.01f);

        if (!allowed)
        {
            lastDeniedTime = Time.unscaledTime;
            if (logStamina)
                Debug.Log("[Stamina] " + name + ": aksi ditolak (biaya " + amount + ", sisa " + currentStamina.ToString("F1") +
                          (isExhausted ? ", kehabisan tenaga" : "") + ").", this);
            onActionDenied.Invoke();
            return false;
        }

        Spend(amount);
        return true;
    }

    /// <summary>
    /// Menguras stamina terus-menerus, dipanggil tiap frame (mis. saat berlari). Mengembalikan false
    /// kalau stamina sudah habis atau baru saja habis pada frame ini, artinya aksinya harus berhenti.
    /// </summary>
    public bool Drain(float amountPerSecond, float deltaTime)
    {
        if (isExhausted || currentStamina <= 0.01f) return false;

        Spend(amountPerSecond * deltaTime);
        return !isExhausted;
    }

    /// <summary>Menambah stamina secara langsung (mis. item pemulih), tanpa melewati jeda pemulihan.</summary>
    public void Restore(float amount)
    {
        if (amount <= 0f) return;

        currentStamina = Mathf.Min(maxStamina, currentStamina + amount);

        if (isExhausted && currentStamina >= exhaustedRecoverThreshold)
        {
            isExhausted = false;
            onRecovered.Invoke();
        }

        onChanged.Invoke(currentStamina);
    }

    /// <summary>Mengisi stamina penuh dan menghapus status kehabisan (respawn / restart level).</summary>
    public void ResetStamina()
    {
        currentStamina = maxStamina;
        isExhausted = false;
        regenResumeAt = 0f;
        onChanged.Invoke(currentStamina);
    }

    /// <summary>Mengubah stamina maksimum (mis. naik level), opsional mengisi penuh.</summary>
    public void SetMax(float newMax, bool refill)
    {
        maxStamina = Mathf.Max(1f, newMax);
        currentStamina = refill ? maxStamina : Mathf.Min(currentStamina, maxStamina);
        exhaustedRecoverThreshold = Mathf.Clamp(exhaustedRecoverThreshold, 0f, maxStamina);
        onChanged.Invoke(currentStamina);
    }

    // ============================================================
    //  INTERNAL
    // ============================================================
    private void Spend(float amount)
    {
        currentStamina = Mathf.Max(0f, currentStamina - amount);

        // Pemulihan ditahan sebentar setiap kali stamina terpakai.
        regenResumeAt = Time.time + regenDelay;

        if (currentStamina <= 0f && !isExhausted)
        {
            // Habis: hukuman jeda pemulihan yang lebih lama, dan aksi terkunci sampai pulih.
            isExhausted = true;
            regenResumeAt = Time.time + exhaustedRegenDelay;

            if (logStamina) Debug.Log("[Stamina] " + name + " kehabisan tenaga.", this);
            onExhausted.Invoke();
        }

        onChanged.Invoke(currentStamina);
    }

    // ============================================================
    //  PROPERTY
    // ============================================================
    public float Current => currentStamina;
    public float Max => maxStamina;

    /// <summary>0..1, siap dipakai untuk mengisi bar stamina.</summary>
    public float Normalized => maxStamina > 0f ? currentStamina / maxStamina : 0f;

    /// <summary>True sejak stamina habis sampai pulih melewati Exhausted Recover Threshold.</summary>
    public bool IsExhausted => isExhausted;

    /// <summary>Waktu (Time.unscaledTime) aksi terakhir ditolak karena stamina kurang. Dipakai HUD untuk berkedip.</summary>
    public float LastDeniedTime => lastDeniedTime;

    // ============================================================
    //  MENU UJI (klik kanan judul komponen saat Play Mode)
    // ============================================================
    [ContextMenu("Test: Drain 30")]
    private void TestDrain30() { Spend(30f); }

    [ContextMenu("Test: Drain Semua (kehabisan)")]
    private void TestDrainAll() { Spend(maxStamina); }

    [ContextMenu("Test: Isi Penuh")]
    private void TestFill() { ResetStamina(); }
}