using UnityEngine;
using UnityEngine.Events;

/// <summary>Jenis pemilik HP, dipakai untuk memilih animasi kematian yang benar.</summary>
public enum HealthOwner
{
    Auto,    // deteksi otomatis dari komponen yang menempel (PlayerMovement / EnemyAI)
    Player,  // pemain: panggil PlayerMovement.PlayDeath()
    Enemy    // musuh: panggil EnemyAI.Die()
}

/// <summary>
/// Sistem HP untuk pemain dan musuh. Satu script ini bisa dipakai di keduanya,
/// pemilik ditentukan dari komponen yang menempel pada GameObject yang sama.
///
/// Flow yang terjadi saat TakeDamage dipanggil dan HP habis:
///   Player: TakeDamage -> TakeHit sudah mengembalikan HitResult.Hit -> HP berkurang
///           -> HP &lt;= 0 -> PlayerMovement.PlayDeath() -> event onDeath
///           -> event onHealthZero
///   Enemy : TakeDamage -> HP berkurang -> HP &lt;= 0 -> EnemyAI.Die()
///           -> event onDeath -> event onHealthZero
///
/// Catatan urutan: PlayDeath() / Die() dipanggil lebih dulu supaya animasi kematian
/// dan penghebusan dunia terjadi sebelum event onHealthZero (yang biasanya dipakai
/// untuk spawn drop item, skor, atau pindah scene).
///
/// Dipakai juga oleh PlayerAttack dan EnemyAttack sebagai sumber angka HP.
/// </summary>
[DisallowMultipleComponent]
public class Health : MonoBehaviour
{
    // ============================================================
    //  HP
    // ============================================================
    [Header("HP")]
    [Tooltip("HP maksimum. Nilai ini juga menjadi nilai awal untuk Player maupun Musuh.")]
    [SerializeField, Min(1f)] private float maxHealth = 100f;

    [Tooltip("HP saat ini. Diisi otomatis dari Max Health saat game dimulai, " +
             "jadi boleh dikosongkan kalau tidak sedang menguji.")]
    [SerializeField] private float currentHealth = 100f;

    [Tooltip("Smoothing HP bar (detik). 0 = Health Bar langsung ikut nilai HP.")]
    [SerializeField, Range(0f, 0.5f)] private float barSmoothTime = 0.1f;

    [Tooltip("Jaga Current Health tetap di antara 0 dan Max Health saat diedit di Inspector.")]
    [SerializeField] private bool clampOnValidate = true;

    // ============================================================
    //  PEMILIK
    // ============================================================
    [Header("Pemilik")]
    [Tooltip("Auto = cek sendiri apakah GameObject ini punya PlayerMovement (pemain) atau EnemyAI (musuh).")]
    [SerializeField] private HealthOwner owner = HealthOwner.Auto;

    // ============================================================
    //  EVENT
    // ============================================================
    [Header("Event")]
    [Tooltip("Dipanggil sekali saat HP mencapai 0. Isi dengan: ubah scene, spawn drop, main musik defeat, dll.")]
    [SerializeField] private UnityEvent onHealthZero = new UnityEvent();

    [Tooltip("Dipanggil setiap kali HP berubah, dengan nilai float = jumlah HP baru. " +
             "Sambungkan ke UI Health Bar (Image.fillAmount = nilai / Max Health).")]
    [SerializeField] private UnityEvent<float> onHealthChanged = new UnityEvent<float>();

    [Tooltip("Dipanggil setiap kali terkena damage, dengan nilai float = jumlah damage yang benar-benar diterima.")]
    [SerializeField] private UnityEvent<float> onDamaged = new UnityEvent<float>();

    [Tooltip("Dipanggil setiap kali terkena damage, dengan parameter posisi penyerang (Vector3) dan jumlah damage. " +
             "Hanya terpicu kalau pemanggil memakai TakeDamage(amount, attackerPosition). " +
             "Hubungkan ke HitVFX.SpawnHitVFX(Vector3, float) untuk efek darah.")]
    [SerializeField] private UnityEvent<Vector3, float> onDamagedWithPosition = new UnityEvent<Vector3, float>();

    // ============================================================
    //  DEBUG
    // ============================================================
    [Header("Debug")]
    [Tooltip("Cetak pesan ke Console setiap kali HP berubah. Matikan setelah selesai debugging.")]
    [SerializeField] private bool logDamage = false;

    // ============================================================
    //  STATE
    // ============================================================
    private PlayerMovement playerMovement;   // terisi kalau ini HP pemain
    private EnemyAI enemyAI;                 // terisi kalau ini HP musuh
    private bool isDead;                     // true kalau HP sudah pernah mencapai 0
    private HealthOwner resolvedOwner = HealthOwner.Player;
    private float displayedHealth;           // HP untuk animasi Health Bar (biar tidak berkedip)

    // ============================================================
    //  UNITY LIFECYCLE
    // ============================================================
    private void Awake()
    {
        ResolveOwner();

        if (currentHealth <= 0f || currentHealth > maxHealth)
            currentHealth = maxHealth;

        displayedHealth = currentHealth;
    }

    private void OnValidate()
    {
        maxHealth = Mathf.Max(1f, maxHealth);
        if (clampOnValidate) currentHealth = Mathf.Clamp(currentHealth, 0f, maxHealth);
    }

    /// <summary>Menentukan pemilik HP berdasarkan komponen yang menempel.</summary>
    private void ResolveOwner()
    {
        if (owner != HealthOwner.Auto)
        {
            resolvedOwner = owner;
        }
        else if (GetComponent<PlayerMovement>() != null)
        {
            resolvedOwner = HealthOwner.Player;
        }
        else if (GetComponent<EnemyAI>() != null)
        {
            resolvedOwner = HealthOwner.Enemy;
        }
        else
        {
            resolvedOwner = HealthOwner.Player;
            Debug.LogWarning("[Health] GameObject '" + name + "' tidak punya PlayerMovement maupun EnemyAI, " +
                             "jadi pemilik dianggap Player. Tambahkan salah satu komponen itu, " +
                             "atau isi kolom 'Owner' di Inspector.", this);
        }

        // Satu GameObject tidak boleh punya dua sistem HP dengan peran berbeda.
        playerMovement = null;
        enemyAI = null;

        if (resolvedOwner == HealthOwner.Player) playerMovement = GetComponent<PlayerMovement>();
        else enemyAI = GetComponent<EnemyAI>();
    }

    private void Update()
    {
        // Health Bar bergerak pelan ke nilai HP, bukan lompat langsung, supaya tidak terlihat berkedip.
        if (barSmoothTime <= 0f)
        {
            displayedHealth = currentHealth;
            return;
        }

        displayedHealth = Mathf.MoveTowards(displayedHealth, currentHealth, maxHealth / barSmoothTime * Time.deltaTime);
    }

    // ============================================================
    //  API PUBLIK
    // ============================================================

    /// <summary>
    /// Kurangi HP. Dipanggil oleh PlayerAttack / EnemyAttack setelah hasil TakeHit()
    /// adalah Hit. Kalau HP habis, animasi kematian yang sesuai dipanggil lebih dulu,
    /// lalu event onHealthZero.
    /// </summary>
    public void TakeDamage(float amount)
    {
        DoTakeDamage(amount, false, Vector3.zero);
    }

    /// <summary>Sama dengan TakeDamage(amount), tapi juga mengirim posisi penyerang
    /// lewat event onDamagedWithPosition. Perilaku HP dan event lama tidak berubah.</summary>
    public void TakeDamage(float amount, Vector3 attackerPosition)
    {
        DoTakeDamage(amount, true, attackerPosition);
    }

    private void DoTakeDamage(float amount, bool hasAttackerPosition, Vector3 attackerPosition)
    {
        if (isDead) return;
        if (amount <= 0f) return;

        // Jangan sampai HP minus terus-terusan dan jadi negatif.
        currentHealth = Mathf.Max(0f, currentHealth - amount);
        isDead = currentHealth <= 0f;

        if (logDamage)
            Debug.Log("[Health] " + name + " kena " + amount + " damage. Sisa HP: " + currentHealth, this);

        onDamaged.Invoke(amount);
        onHealthChanged.Invoke(currentHealth);
        if (hasAttackerPosition) onDamagedWithPosition.Invoke(attackerPosition, amount);

        if (!isDead) return;

        // 1) Bunuh karakter / musuh (memutar animasi death, mematikan AI & collider).
        HandleDeath();

        // 2) Kabari pemanggil (spawn drop, skor, pindah scene).
        onHealthZero.Invoke();
    }

    /// <summary>Menjalankan animasi kematian sesuai jenis pemilik HP.</summary>
    private void HandleDeath()
    {
        if (resolvedOwner == HealthOwner.Player)
        {
            // PlayerMovement sudah punya PlayDeath() yang memicu trigger Die
            // sekaligus memanggil event onDeath miliknya sendiri.
            if (playerMovement != null) playerMovement.PlayDeath();
        }
        else
        {
            // EnemyAI.Die() sudah menghentikan agent, mematikan collider,
            // memicu trigger Die, dan memanggil event onDeath miliknya sendiri.
            if (enemyAI != null) enemyAI.Die();
        }
    }

    /// <summary>Memulihkan HP penuh dan menghidupkan kembali karakter (respawn / restart level).</summary>
    public void ResetHealth()
    {
        currentHealth = maxHealth;
        displayedHealth = currentHealth;
        isDead = false;

        onHealthChanged.Invoke(currentHealth);
    }

    /// <summary>Mengembalikan HP ke nilai tertentu tanpa memicu kematian (mis. untuk cheating / debug).</summary>
    public void SetHealth(float value)
    {
        currentHealth = Mathf.Clamp(value, 0f, maxHealth);
        isDead = currentHealth <= 0f;
        onHealthChanged.Invoke(currentHealth);
    }

    // ============================================================
    //  PROPERTY
    // ============================================================
    public float MaxHealth => maxHealth;
    public float CurrentHealth => currentHealth;

    /// <summary>HP hasil interpolasi, untuk Health Bar yang halus.</summary>
    public float DisplayedHealth => displayedHealth;

    /// <summary>0..1, siap dipakai Image.fillAmount pada UI Health Bar.</summary>
    public float NormalizedHealth => maxHealth > 0f ? currentHealth / maxHealth : 0f;
    public float NormalizedDisplayedHealth => maxHealth > 0f ? displayedHealth / maxHealth : 0f;

    /// <summary>True kalau HP sudah habis. Nama dengan huruf besar agar bisa dibaca dari script lain.</summary>
    public bool IsDead => isDead;

    public HealthOwner Owner => resolvedOwner;

    // ============================================================
    //  MENU UJI (klik kanan judul komponen saat Play Mode)
    // ============================================================
    [ContextMenu("Test: Take 10 Damage")]
    private void TestDamage() { TakeDamage(10f); }

    [ContextMenu("Test: Take 25 Damage")]
    private void TestDamage25() { TakeDamage(25f); }

    [ContextMenu("Test: Kill")]
    private void TestKill() { TakeDamage(maxHealth); }

    [ContextMenu("Test: Reset Health")]
    private void TestReset() { ResetHealth(); }
}