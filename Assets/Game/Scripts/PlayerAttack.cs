using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// Jembatan serangan pemain. Pasang di GameObject pemain yang sama dengan PlayerMovement,
/// lalu sambungkan ke event "On Attack Hit" milik PlayerMovement.
///
/// Alur saat event terpicu (momen pukulan, sudah termasuk hit delay dari PlayerMovement):
///   1. Physics.OverlapSphere di sekitar hitPoint mencari target dengan Tag 'Enemy'.
///   2. Musuh yang ditemukan dikasih damage lewat enemyHealth.TakeDamage.
///   3. Musuh juga dipanggil Stagger() supaya terhuyung dan pemain punya kesempatan menyerang lagi.
///
/// PlayerMovement memanggil SATU dari dua event per serangan, tergantung jenis serangannya:
///   On Attack Hit        -&gt; dipanggil oleh combo biasa saja  -&gt; hubungkan ke PerformHitCheck()
///   On Shield Attack Hit -&gt; dipanggil oleh serangan perisai saja -&gt; hubungkan ke PerformShieldHitCheck()
///
/// PENTING: kedua event HARUS dihubungkan. Kalau hanya "On Attack Hit" yang dihubungkan,
/// serangan perisai (klik kanan) tidak akan pernah memberi damage, karena PlayerMovement
/// tidak memanggil "On Attack Hit" saat serangan perisai berjalan. Menghubungkan kedua event
/// ke PerformHitCheck() juga aman dan tidak membuat damage ganda, sebab satu serangan hanya
/// memicu satu event.
/// </summary>
[RequireComponent(typeof(PlayerMovement))]
[DisallowMultipleComponent]
public class PlayerAttack : MonoBehaviour
{
    // ============================================================
    //  DETEKSI
    // ============================================================
    [Header("Deteksi")]
    [Tooltip("Radius area cek di sekitar titik pukulan (meter). Ini yang menentukan seberapa luas ayunan terasa.")]
    [SerializeField, Range(0.2f, 4f)] private float hitRadius = 1.2f;

    [Tooltip("Tag yang dicari di area pukulan. Isi 'Enemy' (tanpa tanda kutip).")]
    [SerializeField] private string enemyTag = "Enemy";

    [Tooltip("Layer yang boleh diperiksa. Biarkan Everything kalau belum mengatur layer terpisah.")]
    [SerializeField] private LayerMask targetLayers = ~0;

    [Tooltip("Periksa juga Collider ber-Tag trigger. Nyalakan kalau musuh memakai trigger, matikan kalau tidak.")]
    [SerializeField] private QueryTriggerInteraction triggerInteraction = QueryTriggerInteraction.Collide;

    [Tooltip("Kalau true, hanya objek yang punya komponen EnemyAI (atau Health) yang dianggap musuh. " +
             "Lebih aman daripada Tag saja, karena Collider anak dan efek slash ikut terdeteksi.")]
    [SerializeField] private bool requireEnemyComponent = true;

    [Tooltip("Kalau true, hanya satu musuh yang terkena per pukulan (yang paling dekat ke titik pukul). " +
             "Matikan untuk pedang lebar yang menyapu semua musuh sekaligus.")]
    [SerializeField] private bool hitSingleTarget = true;

    // ============================================================
    //  DAMAGE
    // ============================================================
    [Header("Damage")]
    [Tooltip("Damage dasar ke musuh untuk combo biasa.")]
    [SerializeField, Min(0f)] private float damageAmount = 25f;

    [Tooltip("Pengali damage untuk tahap combo. Kosongkan untuk memakai Damage Amount apa adanya.")]
    [SerializeField] private float[] comboDamageMultiplier = new float[] { 1f, 1.2f, 1.6f };

    [Tooltip("Damage khusus serangan perisai (klik kanan). Serangan perisai biasanya lebih berat.")]
    [SerializeField, Min(0f)] private float shieldDamageAmount = 30f;

    [Tooltip("Kalau true, tahap combo yang multiplier-nya tidak ada di daftar Combo Damage Multiplier memakai Damage Amount. " +
             "Kalau false, tahap tersebut tidak memberi damage sama sekali (bisa tidak sengaja saat combo panjang).")]
    [SerializeField] private bool fallbackToBaseDamage = true;

    // ============================================================
    //  STAGGER
    // ============================================================
    [Header("Stagger Musuh")]
    [Tooltip("Panggil EnemyAI.Stagger() saat musuh terkena pukulan, supaya terhuyung.")]
    [SerializeField] private bool staggerOnHit = true;

    [Tooltip("Durasi stagger untuk combo biasa (detik). 0 = pakai Stagger Duration dari EnemyAI.")]
    [SerializeField, Range(0f, 3f)] private float staggerDuration = 0.5f;

    [Tooltip("Durasi stagger untuk serangan perisai (detik). Serangan berat stunned lebih lama. " +
             "0 = pakai Stagger Duration dari EnemyAI.")]
    [SerializeField, Range(0f, 3f)] private float shieldStaggerDuration = 1.1f;

    // ============================================================
    //  EVENT
    // ============================================================
    [Header("Event")]
    [Tooltip("Dipanggil kalau combo biasa mengenai musuh. Isi dengan suara benturan logam, partikel darah.")]
    [SerializeField] private UnityEvent onHitEnemy = new UnityEvent();

    [Tooltip("Dipanggil kalau serangan perisai mengenai musuh.")]
    [SerializeField] private UnityEvent onShieldHitEnemy = new UnityEvent();

    [Tooltip("Dipanggil kalau tidak ada musuh di area pukulan (ayunan meleset).")]
    [SerializeField] private UnityEvent onWhiff = new UnityEvent();

    // ============================================================
    //  DEBUG
    // ============================================================
    [Header("Debug")]
    [SerializeField] private bool logAttack = false;

    // ============================================================
    //  EVENT UNTUK SCRIPT LAIN (mis. AttackVFX)
    // ============================================================
    /// <summary>Dipanggil tiap momen pukulan (ayunan), kena atau meleset. Parameter: true kalau serangan perisai.</summary>
    public event System.Action<bool> Swung;

    /// <summary>
    /// Dipanggil tiap musuh yang terkena damage. Parameter: titik kena (dunia), arah dari pemain ke musuh
    /// (mendatar, sudah dinormalkan), dan true kalau serangan perisai.
    /// </summary>
    public event System.Action<Vector3, Vector3, bool> EnemyHit;

    // ============================================================
    //  STATE
    // ============================================================
    private PlayerMovement playerMovement;
    private readonly Collider[] overlapBuffer = new Collider[24];
    private readonly List<EnemyAI> hitBuffer = new List<EnemyAI>(8);
    private readonly HashSet<EnemyAI> seenBuffer = new HashSet<EnemyAI>();

    // ============================================================
    //  UNITY LIFECYCLE
    // ============================================================
    private void Awake()
    {
        playerMovement = GetComponent<PlayerMovement>();
    }

    // ============================================================
    //  EVENT DARI PlayerMovement
    // ============================================================

    /// <summary>Sambungkan ke UnityEvent "On Attack Hit" milik PlayerMovement.</summary>
    public void PerformHitCheck()
    {
        if (playerMovement == null) playerMovement = GetComponent<PlayerMovement>();
        if (playerMovement == null || playerMovement.IsDead) return;

        // Satu event ini melayani combo biasa dan serangan perisai, jadi damage
        // dan durasi stagger-nya dipilih dari flag serangan yang sedang berjalan.
        bool isShield = playerMovement.IsCurrentAttackShield;
        if (Swung != null) Swung.Invoke(isShield);

        if (isShield)
            ApplyToEnemies(shieldDamageAmount, shieldStaggerDuration, onShieldHitEnemy, true);
        else
            ApplyToEnemies(GetComboDamage(), staggerDuration, onHitEnemy, false);
    }

    /// <summary>
    /// Versi terpisah untuk event "On Shield Attack Hit" milik PlayerMovement.
    /// Pakai ini kalau ingin damage perisai punya aturan sendiri tanpa membaca flag internal.
    /// </summary>
    public void PerformShieldHitCheck()
    {
        if (playerMovement == null) playerMovement = GetComponent<PlayerMovement>();
        if (playerMovement == null || playerMovement.IsDead) return;

        if (Swung != null) Swung.Invoke(true);
        ApplyToEnemies(shieldDamageAmount, shieldStaggerDuration, onShieldHitEnemy, true);
    }

    /// <summary>Mencari musuh di area pukulan lalu mengirim damage ke semuanya.</summary>
    private void ApplyToEnemies(float damage, float stagger, UnityEvent hitEvent, bool isShield)
    {
        if (hitSingleTarget)
        {
            EnemyAI nearest = FindNearestEnemy();
            if (nearest == null)
            {
                if (logAttack) Debug.Log("[PlayerAttack] " + name + ": ayunan meleset, tidak ada musuh di area pukul.", this);
                if (logAttack) LogMissDiagnosis();
                onWhiff.Invoke();
                return;
            }

            DamageEnemy(nearest, damage, stagger, isShield);
        }
        else
        {
            CollectAll();

            if (hitBuffer.Count == 0)
            {
                if (logAttack) Debug.Log("[PlayerAttack] " + name + ": ayunan meleset, tidak ada musuh di area pukul.", this);
                if (logAttack) LogMissDiagnosis();
                onWhiff.Invoke();
                return;
            }

            for (int i = 0; i < hitBuffer.Count; i++)
                DamageEnemy(hitBuffer[i], damage, stagger, isShield);
        }

        hitEvent.Invoke();
    }

    /// <summary>
    /// Menjelaskan di Console KENAPA pukulan meleset: untuk tiap musuh di scene dicetak jarak collider-nya
    /// ke titik pukul, apakah layer-nya masuk Target Layers, dan status collider / hidup-matinya.
    /// Hanya dipanggil saat Log Attack aktif.
    /// </summary>
    private void LogMissDiagnosis()
    {
        Vector3 center = playerMovement.HitPointPosition;
        EnemyAI[] enemies = FindObjectsByType<EnemyAI>(FindObjectsSortMode.None);

        if (enemies.Length == 0)
        {
            Debug.Log("[PlayerAttack] Diagnosis: tidak ada komponen EnemyAI di scene.", this);
            return;
        }

        foreach (EnemyAI enemy in enemies)
        {
            int layer = enemy.gameObject.layer;
            bool layerOk = (targetLayers.value & (1 << layer)) != 0;
            Collider col = enemy.GetComponentInChildren<Collider>();

            string colliderText;
            if (col == null)
            {
                colliderText = "TIDAK punya Collider";
            }
            else
            {
                // Bounds dipakai (bukan ClosestPoint collider) supaya aman untuk Mesh Collider non-convex.
                float distance = Vector3.Distance(center, col.bounds.ClosestPoint(center));
                colliderText = "jarak ke collider " + distance.ToString("F2") + " m (radius pukulan " + hitRadius.ToString("F2") + " m)" +
                               ", collider " + (col.enabled ? "aktif" : "MATI") + (col.isTrigger ? ", trigger" : "");
            }

            Debug.Log("[PlayerAttack] Diagnosis '" + enemy.name + "': " + colliderText +
                      ", layer '" + LayerMask.LayerToName(layer) + "' " + (layerOk ? "termasuk" : "TIDAK termasuk") + " di Target Layers" +
                      ", musuh " + (enemy.IsDead ? "sudah mati" : "hidup") + ".", enemy);
        }
    }

    /// <summary>
    /// Titik di badan musuh tempat efek percikan muncul: titik terdekat pada collider musuh dari titik pukulan,
    /// dijaga di ketinggian dada supaya percikan tidak muncul di kaki saat ayunan rendah.
    /// </summary>
    private Vector3 GetHitPoint(EnemyAI enemy)
    {
        Collider col = enemy.GetComponentInChildren<Collider>();
        if (col == null) return enemy.transform.position + Vector3.up * 1.2f;

        Vector3 point = col.bounds.ClosestPoint(playerMovement.HitPointPosition);

        float minY = enemy.transform.position.y + 0.8f;
        float maxY = Mathf.Max(minY, col.bounds.max.y - 0.3f);
        point.y = Mathf.Clamp(point.y, minY, maxY);

        // Dorong sedikit ke arah pemain supaya efek impact muncul di permukaan
        // collider musuh, bukan tersembunyi di dalamnya (bounds AABB bisa
        // menahan titik di dalam mesh asli).
        Vector3 toPlayer = transform.position - point;
        if (toPlayer.sqrMagnitude > 0.0001f)
            point += toPlayer.normalized * 0.1f;

        return point;
    }

    /// <summary>Memberi damage ke satu musuh lalu membuatnya stagger.</summary>
    private void DamageEnemy(EnemyAI enemy, float damage, float stagger, bool isShield)
    {
        if (enemy == null || enemy.IsDead) return;

        Health enemyHealth = enemy.GetComponent<Health>();
        if (enemyHealth != null)
        {
            // Posisi pemain ikut dikirim, supaya Health.onDamagedWithPosition (HitVFX / efek darah)
            // tahu dari mana serangan datang dan bisa menyemburkan darah ke arah yang benar.
            enemyHealth.TakeDamage(damage, transform.position);
        }
        else if (logAttack)
        {
            Debug.LogWarning("[PlayerAttack] '" + enemy.name + "' tidak punya komponen Health, jadi HP tidak berkurang.", this);
        }

        // Musuh yang HP-nya habis di langkah damage di atas sudah berstatus Dead, jadi tidak
        // perlu di-stagger lagi (Stagger() juga aman dipanggil dua kali).
        if (staggerOnHit && !enemy.IsDead) enemy.Stagger(stagger > 0f ? stagger : -1f);

        // Kabari script efek visual (AttackVFX) di titik yang kena. Dikirim juga untuk pukulan yang
        // membunuh, supaya serangan terakhir tetap menampilkan percikan.
        if (EnemyHit != null)
        {
            Vector3 direction = enemy.transform.position - transform.position;
            direction.y = 0f;
            direction = direction.sqrMagnitude > 0.0001f ? direction.normalized : transform.forward;

            EnemyHit.Invoke(GetHitPoint(enemy), direction, isShield);
        }

        if (logAttack) Debug.Log("[PlayerAttack] " + enemy.name + " kena " + damage + " damage.", this);
    }

    /// <summary>Damage combo sesuai tahap yang sedang dimainkan (0 = atack1, 1 = atack2, ...).</summary>
    private float GetComboDamage()
    {
        if (comboDamageMultiplier == null || comboDamageMultiplier.Length == 0) return damageAmount;

        int index = playerMovement != null ? Mathf.Max(0, playerMovement.CurrentComboIndex) : 0;

        if (index >= comboDamageMultiplier.Length)
        {
            // Tahap combo di luar daftar. Kalau Fallback dimatikan, sengaja tidak ada damage.
            return fallbackToBaseDamage ? damageAmount : 0f;
        }

        float multiplier = comboDamageMultiplier[index];
        if (multiplier <= 0f) return fallbackToBaseDamage ? damageAmount : 0f;

        return damageAmount * multiplier;
    }

    // ============================================================
    //  PENCARIAN TARGET
    // ============================================================
    private int FillBuffer()
    {
        // Titik pusat diambil dari PlayerMovement supaya sama persis dengan titik
        // tempat efek slash di-spawn (hitPoint, atau depan karakter + attack range).
        return Physics.OverlapSphereNonAlloc(playerMovement.HitPointPosition, hitRadius, overlapBuffer,
                                            targetLayers, triggerInteraction);
    }

    /// <summary>Musuh paling dekat ke titik pukulan, atau null.</summary>
    private EnemyAI FindNearestEnemy()
    {
        Vector3 center = playerMovement.HitPointPosition;
        int count = FillBuffer();

        EnemyAI nearest = null;
        float nearestSqr = float.MaxValue;

        for (int i = 0; i < count; i++)
        {
            EnemyAI enemy = ResolveEnemy(overlapBuffer[i]);
            if (enemy == null) continue;

            float sqr = (enemy.transform.position - center).sqrMagnitude;
            if (sqr >= nearestSqr) continue;

            nearestSqr = sqr;
            nearest = enemy;
        }

        return nearest;
    }

    /// <summary>
    /// Mengubah collider yang tertangkap menjadi musuh yang valid.
    /// GetComponentInParent dipakai karena Collider musuh sering ada di anak objek.
    /// </summary>
    private EnemyAI ResolveEnemy(Collider col)
    {
        if (col == null) return null;

        bool tagged = !string.IsNullOrEmpty(enemyTag) &&
                      (col.CompareTag(enemyTag) || col.transform.root.CompareTag(enemyTag));

        EnemyAI enemy = col.GetComponentInParent<EnemyAI>();

        if (requireEnemyComponent)
        {
            // Komponen jadi penyaring utama. Ini yang membuat efek slash, propel, atau
            // child collider lain yang kebetulan ikut ter-tag tidak ikut terkena damage.
            return enemy != null && !enemy.IsDead ? enemy : null;
        }

        // Mode bebas: Tag 'Enemy' yang menentukan, EnemyAI hanya bonus untuk Stagger().
        if (!tagged) return null;

        return enemy != null && !enemy.IsDead ? enemy : null;
    }

    /// <summary>Mengisi hitBuffer dengan semua musuh unik di area pukulan (mode cleave).</summary>
    private void CollectAll()
    {
        hitBuffer.Clear();
        seenBuffer.Clear();

        int count = FillBuffer();

        for (int i = 0; i < count; i++)
        {
            EnemyAI enemy = ResolveEnemy(overlapBuffer[i]);
            if (enemy == null || !seenBuffer.Add(enemy)) continue;   // dedup: satu musuh bisa punya banyak collider

            hitBuffer.Add(enemy);
        }
    }

    // ============================================================
    //  GIZMO
    // ============================================================
    private void OnDrawGizmosSelected()
    {
        Vector3 center = playerMovement != null
            ? playerMovement.HitPointPosition
            : transform.position + transform.forward * 1.4f;

        Gizmos.color = new Color(1f, 0.2f, 0.2f, 0.8f);
        Gizmos.DrawWireSphere(center, hitRadius);

        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(center, 0.1f);
    }
}