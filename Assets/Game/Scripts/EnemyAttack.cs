using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// Jembatan serangan musuh. Pasang di GameObject musuh yang sama dengan EnemyAI,
/// lalu sambungkan ke event "On Attack Hit" milik EnemyAI.
///
/// Alur saat event terpicu (momen pukulan, bukan saat musuh mulai mengayun):
///   1. Physics.OverlapSphere di depan musuh mencari target dengan Tag 'Player'.
///   2. Player yang ditemukan dipanggil TakeHit(transform.position).
///   3. Hasil return-nya dibaca:
///        Hit        -&gt; HP pemain berkurang (playerHealth.TakeDamage)
///        Parried    -&gt; pemain berhasil parry: musuh stagger, tidak ada damage
///        Invincible -&gt; pemain sedang dodge / kebal: tidak ada apa-apa
///        Dead       -&gt; pemain sudah mati: tidak ada apa-apa
///
/// Area cek memakai arah hadap musuh saat ini, bukan arah ke pemain. EnemyAI sudah
/// mengunci arah setelah bagian animasi tertentu (Track Player Until), jadi pemain
/// bisa menghindar ke samping setelah telegraph. Ini disengaja.
/// </summary>
[RequireComponent(typeof(EnemyAI))]
[DisallowMultipleComponent]
public class EnemyAttack : MonoBehaviour
{
    // ============================================================
    //  DETEKSI
    // ============================================================
    [Header("Deteksi")]
    [Tooltip("Radius area cek di depan musuh (meter). Sesuaikan dengan jangkauan senjata musuh.")]
    [SerializeField, Range(0.2f, 5f)] private float hitRadius = 1.5f;

    [Tooltip("Seberapa jauh pusat area cek dari posisi musuh (meter). " +
             "Kalau Auto Offset aktif, nilainya mengikuti Attack Range dari EnemyAI " +
             "(dibagi dua) supaya titik cek ikut berubah kalau jarak serang diedit.")]
    [SerializeField, Range(0f, 4f)] private float hitOffset = 1f;

    [Tooltip("Centang supaya pusat area cek mengikuti Attack Range milik EnemyAI. " +
             "Matikan kalau mau mengaturnya manual di kolom Offset.")]
    [SerializeField] private bool autoOffsetFromAttackRange = true;

    [Tooltip("Tag yang dicari di area depan. Isi 'Player' (tanpa tanda kutip).")]
    [SerializeField] private string playerTag = "Player";

    [Tooltip("Layer yang boleh diperiksa. Biarkan Everything kalau belum mengatur layer terpisah.")]
    [SerializeField] private LayerMask targetLayers = ~0;

    [Tooltip("Periksa juga Collider ber-Tag trigger. Nyalakan kalau target memakai trigger, " +
             "matikan kalau tidak (lebih hemat performa).")]
    [SerializeField] private QueryTriggerInteraction triggerInteraction = QueryTriggerInteraction.Collide;

    [Tooltip("Kalau true, hanya objek yang punya komponen PlayerMovement di atasnya (atau induknya) yang dianggap target. " +
             "Lebih aman daripada Tag saja, karena Collider anak dan efek slash ikut terdeteksi di OverlapSphere.")]
    [SerializeField] private bool requirePlayerMovementComponent = true;

    [Tooltip("Kalau true, hanya satu pemain yang terkena per pukulan (yang paling dekat dengan pusat cek).")]
    [SerializeField] private bool hitSingleTarget = true;

    // ============================================================
    //  DAMAGE
    // ============================================================
    [Header("Damage")]
    [Tooltip("Damage ke pemain saat serangan benar-benar kena.")]
    [SerializeField, Min(0f)] private float damageAmount = 15f;

    [Tooltip("Damage per variasi serangan (atack1, atack2, ...). " +
             "Kolom pertama untuk variasi pertama. Kalau jumlah kolom kurang dari Attack Variants " +
             "pada EnemyAI, nilai Damage Amount dipakai sebagai cadangan.")]
    [SerializeField] private float[] damagePerVariant = new float[] { 12f, 18f };

    [Tooltip("Saat pemain berhasil parry, buat musuh stagger (terhuyung) supaya ada kesempatan riposte.")]
    [SerializeField] private bool staggerOnParried = true;

    [Tooltip("Durasi stagger khusus saat dipatah (detik). 0 = pakai Stagger Duration dari EnemyAI. " +
             "Nilai besar = kesempatan riposte lebih panjang.")]
    [SerializeField, Range(0f, 3f)] private float parriedStaggerDuration = 1.2f;

    // ============================================================
    //  EVENT
    // ============================================================
    [Header("Event")]
    [Tooltip("Dipanggil kalau serangan kena pemain (HP berkurang). Isi dengan suara, partikel darah, hit-stop.")]
    [SerializeField] private UnityEvent onHitPlayer = new UnityEvent();

    [Tooltip("Dipanggil kalau pemain berhasil parry. Isi dengan suara 'clang' atau time freeze singkat.")]
    [SerializeField] private UnityEvent onParriedByPlayer = new UnityEvent();

    [Tooltip("Dipanggil kalau area cek tidak menemukan pemain (serangan meleset). Cocok untuk bunyi 'whiff'.")]
    [SerializeField] private UnityEvent onWhiff = new UnityEvent();

    // ============================================================
    //  DEBUG
    // ============================================================
    [Header("Debug")]
    [Tooltip("Cetak hasil tiap pukulan ke Console. Matikan setelah selesai debugging.")]
    [SerializeField] private bool logAttack = false;

    // ============================================================
    //  STATE
    // ============================================================
    private EnemyAI enemyAI;
    private readonly Collider[] overlapBuffer = new Collider[16];
    private readonly List<PlayerMovement> hitBuffer = new List<PlayerMovement>(4);
    private readonly HashSet<PlayerMovement> seenBuffer = new HashSet<PlayerMovement>();

    // ============================================================
    //  UNITY LIFECYCLE
    // ============================================================
    private void Awake()
    {
        enemyAI = GetComponent<EnemyAI>();
    }

    // ============================================================
    //  EVENT DARI EnemyAI (ON ATTACK HIT)
    // ============================================================

    /// <summary>
    /// Satu-satunya pintu masuk dari event "On Attack Hit" milik EnemyAI.
    /// Tanpa parameter supaya bisa ditarik langsung ke slot UnityEvent di Inspector.
    /// </summary>
    public void PerformHitCheck()
    {
        if (enemyAI == null) enemyAI = GetComponent<EnemyAI>();
        if (enemyAI == null || enemyAI.IsDead) return;

        if (hitSingleTarget)
        {
            PlayerMovement nearest = FindNearestPlayer();
            if (nearest == null)
            {
                if (logAttack) Debug.Log("[EnemyAttack] " + name + ": pukulan meleset, tidak ada pemain di area depan.", this);
                onWhiff.Invoke();
                return;
            }

            ResolveHit(nearest);
            return;
        }

        // Mode area: semua player di dalam satu pukulan terkena.
        CollectAll();
        if (hitBuffer.Count == 0)
        {
            if (logAttack) Debug.Log("[EnemyAttack] " + name + ": pukulan meleset, tidak ada pemain di area depan.", this);
            onWhiff.Invoke();
            return;
        }

        for (int i = 0; i < hitBuffer.Count; i++)
            ResolveHit(hitBuffer[i]);
    }

    /// <summary>Memproses satu pemain yang terkena: baca hasil TakeHit, lalu berlakukan.</summary>
    private void ResolveHit(PlayerMovement player)
    {
        // Satu-satunya request ke pemain. PlayerMovement yang memutuskan sendiri
        // apakah kena, dipatah, atau sedang kebal.
        HitResult result = player.TakeHit(transform.position);

        switch (result)
        {
            case HitResult.Hit:
                Health playerHealth = player.GetComponent<Health>();

                if (playerHealth != null)
                {
                    // Posisi musuh ikut dikirim, supaya Health.onDamagedWithPosition (HitVFX / efek darah)
                    // tahu dari mana serangan datang dan bisa menyemburkan darah ke arah yang benar.
                    playerHealth.TakeDamage(GetDamage(), transform.position);
                }
                else if (logAttack)
                {
                    Debug.LogWarning("[EnemyAttack] '" + player.name + "' tidak punya komponen Health, jadi HP tidak berkurang.", this);
                }

                onHitPlayer.Invoke();
                break;

            case HitResult.Parried:
                // Parry berhasil: tidak ada damage, tapi musuh terhuyung.
                if (staggerOnParried)
                    enemyAI.Stagger(parriedStaggerDuration > 0f ? parriedStaggerDuration : -1f);

                onParriedByPlayer.Invoke();
                break;

            case HitResult.Invincible:
            case HitResult.Dead:
            default:
                // Tidak ada damage dan tidak ada reaksi. Normal saat pemain dodge atau sudah mati.
                break;
        }
    }

    /// <summary>Damage untuk variasi serangan yang sedang berjalan.</summary>
    private float GetDamage()
    {
        int index = enemyAI != null ? enemyAI.CurrentAttackIndex : 0;

        if (damagePerVariant != null && index >= 0 && index < damagePerVariant.Length)
        {
            float value = damagePerVariant[index];
            if (value > 0f) return value;
        }

        return damageAmount;
    }

    // ============================================================
    //  PENCARIAN TARGET
    // ============================================================

    /// <summary>Jumlah collider yang tertangkap area cek, tanpa alokasi array baru tiapframe.</summary>
    private int FillBuffer()
    {
        return Physics.OverlapSphereNonAlloc(GetCheckPosition(), hitRadius, overlapBuffer, targetLayers, triggerInteraction);
    }

    /// <summary>Player paling dekat dengan pusat cek, atau null kalau tidak ada.</summary>
    private PlayerMovement FindNearestPlayer()
    {
        Vector3 center = GetCheckPosition();
        int count = FillBuffer();

        PlayerMovement nearest = null;
        float nearestSqr = float.MaxValue;

        for (int i = 0; i < count; i++)
        {
            PlayerMovement player = ResolvePlayer(overlapBuffer[i]);
            if (player == null) continue;

            float sqr = (player.transform.position - center).sqrMagnitude;
            if (sqr >= nearestSqr) continue;

            nearestSqr = sqr;
            nearest = player;
        }

        return nearest;
    }

    /// <summary>
    /// Mengubah collider yang tertangkap menjadi PlayerMovement yang valid.
    /// Perlu GetComponentInParent karena Collider sering ada di anak objek (badan, shield, Capsule).
    /// </summary>
    private PlayerMovement ResolvePlayer(Collider col)
    {
        if (col == null) return null;

        // Tag dicek di collider itu sendiri dan di root-nya, karena tag sering hanya
        // diisi pada GameObject akar, sedangkan collider ada di anak.
        bool tagged = !string.IsNullOrEmpty(playerTag) &&
                      (col.CompareTag(playerTag) || col.transform.root.CompareTag(playerTag));

        PlayerMovement player = col.GetComponentInParent<PlayerMovement>();

        if (requirePlayerMovementComponent)
        {
            // Komponen jadi penyaring utama: efek slash dan anak collider lain ikut ter-detect
            // oleh OverlapSphere, tapi tidak dianggap target kalau tidak punya PlayerMovement.
            return player != null && !player.IsDead ? player : null;
        }

        // Mode bebas: Tag 'Player' yang menentukan.
        if (!tagged) return null;

        return player != null && !player.IsDead ? player : null;
    }

    /// <summary>
    /// Mengisi hitBuffer dengan semua player unik di area cek.
    /// Dipakai saat Hit Single Target dimatikan (mode cleave).
    /// </summary>
    private void CollectAll()
    {
        hitBuffer.Clear();
        seenBuffer.Clear();

        int count = FillBuffer();

        for (int i = 0; i < count; i++)
        {
            PlayerMovement player = ResolvePlayer(overlapBuffer[i]);
            // Bisa lebih dari satu collider untuk player yang sama, jadi wajib dedup.
            if (player == null || !seenBuffer.Add(player)) continue;

            hitBuffer.Add(player);
        }
    }

    /// <summary>Pusat area cek: di depan musuh, opsional mengikuti Attack Range EnemyAI.</summary>
    private Vector3 GetCheckPosition()
    {
        float offset = hitOffset;

        if (autoOffsetFromAttackRange && enemyAI != null)
            offset = Mathf.Min(hitOffset, enemyAI.AttackRange * 0.5f);

        Vector3 forward = transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;

        return transform.position + forward.normalized * offset;
    }

    // ============================================================
    //  GIZMO
    // ============================================================
    private void OnDrawGizmosSelected()
    {
        Vector3 forward = transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;

        float offset = autoOffsetFromAttackRange && enemyAI != null
            ? Mathf.Min(hitOffset, enemyAI.AttackRange * 0.5f)
            : hitOffset;

        Gizmos.color = new Color(1f, 0.35f, 0.1f, 0.85f);
        Gizmos.DrawWireSphere(transform.position + forward.normalized * offset, hitRadius);
    }
}