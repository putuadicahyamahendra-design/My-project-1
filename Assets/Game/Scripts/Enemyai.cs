using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Events;

/// <summary>Status perilaku musuh (state machine sederhana).</summary>
public enum EnemyState
{
    Idle,      // berjaga, menunggu pemain mendekat
    Roar,      // meraung sekali saat pertama mendeteksi pemain
    Chase,     // mengejar pemain / berdiri di jarak serang
    Attack,    // sedang memainkan animasi serangan
    Stagger,   // terkena pukulan, terkunci sebentar
    Dead       // mati
}

/// <summary>
/// AI musuh dasar: berjaga -> meraung -> mengejar -> menyerang, memakai NavMeshAgent.
/// Damage ke pemain / dari pemain lewat event onAttackHit (dihubungkan ke EnemyAttack)
/// dan method Stagger() / Die() (dipanggil dari PlayerAttack dan Health).
///
/// Perilaku pembatalan serangan: kalau pemain menjauh sebelum titik pukulan,
/// serangan dibatalkan dan musuh langsung kembali mengejar. Ini diatur di
/// Cancel Attack If Out Of Range.
///
/// Parameter Animator musuh (nama harus sama persis, case sensitive):
///   Speed        (Float)   0 = diam, 0.5 = jalan, 1 = lari
///   Attack       (Trigger) mulai serangan
///   AttackIndex  (Int)     0 = atack1, 1 = atack2
///   Hit          (Trigger) terkena pukulan (gethit)
///   Die          (Trigger) mati (death)
///   Roar         (Trigger) raungan saat mendeteksi pemain
///
/// Nama state serangan di Animator harus "atack1", "atack2", ... (sama dengan nama klipnya),
/// supaya skrip bisa membaca kemajuan animasi dan menentukan momen pukulan secara akurat.
///
/// Uji tanpa lawanan: klik kanan judul komponen EnemyAI di Inspector (saat Play Mode),
/// lalu pilih "Test: Stagger", "Test: Die", atau "Test: Cancel Attack".
/// </summary>
[RequireComponent(typeof(NavMeshAgent))]
[DisallowMultipleComponent]
public class EnemyAI : MonoBehaviour
{
    // ============================================================
    //  HASH PARAMETER ANIMATOR
    // ============================================================
    private static readonly int SpeedHash = Animator.StringToHash("Speed");
    private static readonly int AttackHash = Animator.StringToHash("Attack");
    private static readonly int AttackIndexHash = Animator.StringToHash("AttackIndex");
    private static readonly int HitHash = Animator.StringToHash("Hit");
    private static readonly int DieHash = Animator.StringToHash("Die");
    private static readonly int RoarHash = Animator.StringToHash("Roar");

    // ============================================================
    //  REFERENSI
    // ============================================================
    [Header("Referensi")]
    [Tooltip("Animator milik musuh (root / anak). Kalau kosong akan dicari otomatis.")]
    [SerializeField] private Animator animator;

    [Tooltip("Target yang dikejar. Kalau kosong akan dicari otomatis lewat komponen PlayerMovement.")]
    [SerializeField] private Transform target;

    [Tooltip("Matikan Root Motion pada Animator. Gerakan diatur NavMeshAgent, jadi Root Motion yang aktif bisa bentrok.")]
    [SerializeField] private bool disableRootMotion = true;

    // ============================================================
    //  DETEKSI
    // ============================================================
    [Header("Deteksi")]
    [Tooltip("Jarak (meter) pemain mulai terdeteksi saat musuh sedang berjaga.")]
    [SerializeField, Range(1f, 50f)] private float detectionRange = 12f;

    [Tooltip("Kalau pemain lebih jauh dari ini, musuh berhenti mengejar dan kembali berjaga.")]
    [SerializeField, Range(2f, 80f)] private float loseRange = 25f;

    [Tooltip("Kalau true, musuh meraung sekali saat pertama kali mendeteksi pemain.")]
    [SerializeField] private bool roarOnFirstDetect = true;

    [Tooltip("Panjang klip 'roar' (detik), dipakai kalau klipnya tidak ditemukan otomatis di Animator Controller.")]
    [SerializeField, Range(0.5f, 6f)] private float fallbackRoarLength = 2f;

    // ============================================================
    //  GERAK
    // ============================================================
    [Header("Gerak")]
    [Tooltip("Kecepatan jalan (m/s). Dikirim ke Animator sebagai Speed = 0.5")]
    [SerializeField, Range(0.5f, 8f)] private float walkSpeed = 1.8f;

    [Tooltip("Kecepatan lari (m/s). Dikirim ke Animator sebagai Speed = 1.0")]
    [SerializeField, Range(1f, 15f)] private float runSpeed = 4.5f;

    [Tooltip("Kalau pemain lebih dekat dari ini, musuh berjalan; kalau lebih jauh, musuh berlari.")]
    [SerializeField, Range(1f, 20f)] private float walkDistance = 5f;

    [Tooltip("Kecepatan memutar badan (derajat per detik).")]
    [SerializeField, Range(60f, 1080f)] private float turnSpeed = 360f;

    [Tooltip("Seberapa sering tujuan NavMeshAgent diperbarui (detik). Lebih kecil = lebih akurat tapi lebih berat.")]
    [SerializeField, Range(0.05f, 1f)] private float repathInterval = 0.2f;

    // ============================================================
    //  SERANGAN
    // ============================================================
    [Header("Serangan")]
    [Tooltip("Jarak (meter) musuh mulai menyerang.")]
    [SerializeField, Range(0.5f, 8f)] private float attackRange = 2.2f;

    [Tooltip("Musuh hanya menyerang kalau badannya menghadap pemain dalam sudut ini (derajat).")]
    [SerializeField, Range(5f, 180f)] private float attackAngle = 45f;

    [Tooltip("Jeda antar serangan (detik).")]
    [SerializeField, Range(0f, 10f)] private float attackCooldown = 1.5f;

    [Tooltip("Jumlah variasi serangan: 1 = hanya atack1, 2 = atack1 dan atack2 (dipilih acak).")]
    [SerializeField, Range(1, 4)] private int attackVariants = 2;

    [Tooltip("Musuh mengikuti arah pemain hanya sampai bagian animasi ini (0..1). " +
             "Setelah itu arahnya dikunci, jadi pemain bisa menghindar ke samping (dodge).")]
    [SerializeField, Range(0f, 1f)] private float trackPlayerUntil = 0.35f;

    [Tooltip("Bagian animasi (0..1) saat pukulan mengenai. Event On Attack Hit dipanggil di titik ini. " +
             "Diabaikan kalau Instant Damage On Attack Start aktif.")]
    [SerializeField, Range(0.05f, 1f)] private float hitMoment = 0.5f;

    [Tooltip("Kalau true, damage langsung diberikan saat serangan dimulai (awal animasi), " +
             "tanpa menunggu Hit Moment. Kalau false, damage mengikuti Hit Moment seperti biasa.")]
    [SerializeField] private bool instantDamageOnAttackStart = true;

    [Tooltip("Serangan dianggap selesai (musuh boleh bergerak lagi) di bagian animasi ini (0..1).")]
    [SerializeField, Range(0.3f, 1f)] private float attackEndAt = 0.95f;

    [Tooltip("Durasi serangan (detik) kalau state atack1/atack2 tidak ditemukan di Animator. Hanya cadangan.")]
    [SerializeField, Range(0.3f, 5f)] private float fallbackAttackDuration = 1.6f;

    [Tooltip("Batalkan serangan kalau pemain menjauh sebelum pukulan terjadi, supaya musuh tidak " +
             "menyelesaikan animasi sampai habis dengan tangan hampa. Pukulan yang sudah mengenai " +
             "pemain tetap dibiarkan selesai.")]
    [SerializeField] private bool cancelAttackIfOutOfRange = true;

    [Tooltip("Seberapa jauh pemain boleh menjauh dari Attack Range sebelum serangan dibatalkan (meter). " +
             "Nilai ini jadi penanda: 0.5 berarti batal kalau jarak > Attack Range + 0.5.")]
    [SerializeField, Range(0f, 3f)] private float cancelRangeLeeway = 0.5f;

    [Tooltip("Porsi jeda antar serangan yang dipakai setelah serangan dibatalkan (0..1). " +
             "0.5 = setengah Attack Cooldown, supaya musuh tidak langsung menyerang lagi " +
             "setelah gagal menjangkau pemain. 1 = sama seperti selesai normal.")]
    [SerializeField, Range(0f, 1f)] private float cancelledAttackCooldownScale = 0.5f;

    [Tooltip("Nama state Animator untuk kembali ke gerak setelah serangan dibatalkan. " +
             "Kalau tidak ada di Animator, skrip mencoba 'walk' lalu 'idle'.")]
    [SerializeField] private string locomotionStateName = "idle";

    [Tooltip("Dipanggil tepat saat pukulan mengenai (Hit Moment). Sambungkan ke EnemyAttack untuk melukai pemain. " +
             "Index serangan yang sedang berjalan ada di properti CurrentAttackIndex.")]
    [SerializeField] private UnityEvent onAttackHit = new UnityEvent();

    // ============================================================
    //  STAGGER & KEMATIAN
    // ============================================================
    [Header("Stagger & Kematian")]
    [Tooltip("Lama musuh terkunci setelah terkena pukulan (detik).")]
    [SerializeField, Range(0.1f, 5f)] private float staggerDuration = 0.8f;

    [Tooltip("Matikan semua Collider saat mati, supaya mayatnya tidak menghalangi pemain.")]
    [SerializeField] private bool disableCollidersOnDeath = true;

    [Tooltip("Dipanggil sekali saat musuh mati (mis. drop item, tambah XP).")]
    [SerializeField] private UnityEvent onDeath = new UnityEvent();

    // ============================================================
    //  DEBUG
    // ============================================================
    [Header("Debug")]
    [Tooltip("Tampilkan nama state di atas kepala musuh saat Play Mode.")]
    [SerializeField] private bool showDebugInfo = true;

    // ============================================================
    //  STATE INTERNAL
    // ============================================================
    private NavMeshAgent agent;
    private PlayerMovement playerMovement;   // untuk mengecek apakah pemain sudah mati

    private EnemyState state = EnemyState.Idle;
    private bool hasRoared;                  // sudah pernah meraung (hanya sekali)
    private float roarClipLength;            // panjang klip roar (detik)
    private float roarTimer;                 // sisa waktu raungan
    private float staggerTimer;              // sisa waktu stagger
    private float repathTimer;               // hitung mundur pembaruan tujuan
    private float attackCooldownTimer;       // sisa jeda sebelum boleh menyerang lagi

    // --- state serangan ---
    private int attackIndex;                 // 0 = atack1, 1 = atack2
    private int lastAttackIndex = -1;        // supaya tidak mengulang serangan yang sama terus
    private int attackStateHash;             // hash nama state serangan yang sedang dimainkan
    private bool attackDrivenByAnimator;     // kemajuan serangan dibaca dari Animator (bukan timer)
    private bool attackStateEntered;         // Animator sudah masuk ke state serangan
    private bool attackHitFired;             // momen pukulan sudah dipanggil
    private float attackElapsed;             // waktu sejak serangan dimulai
    private bool attackStartedInSameState;   // serangan baru dimulai saat Animator masih di state serangan yang sama (atack1 -> atack1)
    private float lastAttackNormalized;      // normalizedTime terakhir state lama, untuk mendeteksi state yang diulang dari awal

    private bool warnedNoNavMesh;            // peringatan NavMesh hanya sekali

    // ============================================================
    //  UNITY LIFECYCLE
    // ============================================================
    private void Reset()
    {
        animator = GetComponentInChildren<Animator>();
    }

    private void Awake()
    {
        agent = GetComponent<NavMeshAgent>();

        if (animator == null)
            animator = GetComponentInChildren<Animator>();

        if (animator != null && disableRootMotion)
            animator.applyRootMotion = false;

        // Rotasi diatur skrip ini (bukan agent) supaya bisa dikunci saat menyerang.
        agent.updateRotation = false;
        agent.stoppingDistance = attackRange * 0.8f;
        agent.speed = walkSpeed;

        if (target == null)
        {
            playerMovement = FindAnyObjectByType<PlayerMovement>();
            if (playerMovement != null) target = playerMovement.transform;
        }
        else
        {
            playerMovement = target.GetComponent<PlayerMovement>();
        }

        roarClipLength = FindClipLength("roar", fallbackRoarLength);

        ValidateAnimatorSetup();
    }

    private void OnValidate()
    {
        runSpeed = Mathf.Max(runSpeed, walkSpeed + 0.1f);          // lari harus lebih cepat dari jalan
        loseRange = Mathf.Max(loseRange, detectionRange + 1f);     // jarak lepas harus lebih jauh dari deteksi
        attackEndAt = Mathf.Max(attackEndAt, hitMoment + 0.05f);   // serangan selesai setelah momen pukulan
        cancelRangeLeeway = Mathf.Max(0f, cancelRangeLeeway); // penanda jarak tidak boleh negatif
    }

    private void Start()
    {
        if (animator != null)
        {
            animator.SetFloat(SpeedHash, 0f);
            animator.SetInteger(AttackIndexHash, 0);
            animator.ResetTrigger(AttackHash);
            animator.ResetTrigger(HitHash);
            animator.ResetTrigger(DieHash);
            animator.ResetTrigger(RoarHash);
        }

        CheckNavMesh();
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        attackCooldownTimer -= dt;

        if (state == EnemyState.Dead)
        {
            PushToAnimator(dt);
            return;
        }

        // Pemain sudah mati atau tidak ada: berhenti dan kembali berjaga.
        bool targetAlive = target != null && !(playerMovement != null && playerMovement.IsDead);
        float distance = target != null ? FlatDistance(target.position) : float.MaxValue;

        switch (state)
        {
            case EnemyState.Idle: TickIdle(targetAlive, distance); break;
            case EnemyState.Roar: TickRoar(targetAlive, dt); break;
            case EnemyState.Chase: TickChase(targetAlive, distance, dt); break;
            case EnemyState.Attack: TickAttack(targetAlive, distance, dt); break;
            case EnemyState.Stagger: TickStagger(targetAlive, dt); break;
        }

        PushToAnimator(dt);
    }

    // ============================================================
    //  1. IDLE (BERJAGA)
    // ============================================================
    private void TickIdle(bool targetAlive, float distance)
    {
        StopAgent();

        if (!targetAlive || distance > detectionRange) return;

        // Pemain terdeteksi.
        if (roarOnFirstDetect && !hasRoared) EnterRoar();
        else state = EnemyState.Chase;
    }

    // ============================================================
    //  2. ROAR (RAUNGAN PERTAMA)
    // ============================================================
    private void EnterRoar()
    {
        state = EnemyState.Roar;
        hasRoared = true;
        roarTimer = roarClipLength;

        StopAgent();
        if (animator != null) animator.SetTrigger(RoarHash);
    }

    private void TickRoar(bool targetAlive, float dt)
    {
        StopAgent();

        // Menghadap pemain selama meraung.
        if (target != null) RotateToward(target.position - transform.position, dt);

        roarTimer -= dt;
        if (roarTimer <= 0f)
            state = targetAlive ? EnemyState.Chase : EnemyState.Idle;
    }

    // ============================================================
    //  3. CHASE (MENGEJAR)
    // ============================================================
    private void TickChase(bool targetAlive, float distance, float dt)
    {
        // Pemain mati atau terlalu jauh: kembali berjaga.
        if (!targetAlive || distance > loseRange)
        {
            state = EnemyState.Idle;
            StopAgent();
            return;
        }

        if (distance <= attackRange)
        {
            // Sudah di jarak serang: berhenti, hadap pemain, lalu serang kalau siap.
            StopAgent();
            RotateToward(target.position - transform.position, dt);

            if (attackCooldownTimer <= 0f && AngleToTarget() <= attackAngle)
                EnterAttack();
        }
        else
        {
            MoveTowardTarget(distance, dt);
        }
    }

    private void MoveTowardTarget(float distance, float dt)
    {
        if (!agent.isOnNavMesh)
        {
            CheckNavMesh();
            return;
        }

        agent.isStopped = false;

        // Jalan kalau dekat, lari kalau jauh; kecepatan naik/turun halus.
        float desiredSpeed = distance > walkDistance ? runSpeed : walkSpeed;
        agent.speed = Mathf.MoveTowards(agent.speed, desiredSpeed, 10f * dt);

        repathTimer -= dt;
        if (repathTimer <= 0f)
        {
            repathTimer = repathInterval;
            agent.SetDestination(target.position);
        }

        // Badan menghadap arah gerak; kalau belum bergerak, hadap pemain.
        Vector3 moveDirection = agent.desiredVelocity;
        if (moveDirection.sqrMagnitude > 0.01f)
            RotateToward(moveDirection, dt);
        else
            RotateToward(target.position - transform.position, dt);
    }

    // ============================================================
    //  4. ATTACK
    // ============================================================
    private void EnterAttack()
    {
        state = EnemyState.Attack;
        StopAgent();

        // Pilih variasi serangan secara acak, hindari mengulang yang sama berturut-turut.
        attackIndex = Random.Range(0, attackVariants);
        if (attackVariants > 1 && attackIndex == lastAttackIndex)
            attackIndex = (attackIndex + 1) % attackVariants;
        lastAttackIndex = attackIndex;

        attackHitFired = false;
        attackElapsed = 0f;
        attackStateEntered = false;
        attackStartedInSameState = false;

        // Damage instan: berikan pukulan seketika saat serangan dimulai,
        // tanpa menunggu animasi berjalan sampai Hit Moment.
        // Flag attackHitFired dipasang supaya pukulan tidak terpicu dua kali.
        if (instantDamageOnAttackStart)
        {
            attackHitFired = true;
            onAttackHit.Invoke();
        }

        // Cari state serangan di Animator ("atack1" atau ejaan "attack1").
        attackDrivenByAnimator = false;
        if (animator != null)
        {
            int stateHash = Animator.StringToHash("atack" + (attackIndex + 1));
            if (!animator.HasState(0, stateHash))
                stateHash = Animator.StringToHash("attack" + (attackIndex + 1));

            if (animator.HasState(0, stateHash))
            {
                attackDrivenByAnimator = true;
                attackStateHash = stateHash;

                // Kalau Animator masih berada di state serangan yang sama (serangan beruntun),
                // state lama itu belum boleh dianggap sebagai serangan yang baru.
                AnimatorStateInfo now = animator.GetCurrentAnimatorStateInfo(0);
                attackStartedInSameState = now.shortNameHash == stateHash;
                lastAttackNormalized = attackStartedInSameState ? now.normalizedTime : 0f;
            }

            animator.SetInteger(AttackIndexHash, attackIndex);
            animator.SetTrigger(AttackHash);
        }
    }

    private void TickAttack(bool targetAlive, float distance, float dt)
    {
        attackElapsed += dt;

        // Jaga-jaga kalau state Attack dipaksa dari luar tanpa lewat EnterAttack:
        // tetap berikan damage instan sebelum pengecekan progress apa pun.
        if (instantDamageOnAttackStart && !attackHitFired)
        {
            attackHitFired = true;
            onAttackHit.Invoke();
        }

        float progress;          // kemajuan serangan 0..1
        bool finished = false;

        if (attackDrivenByAnimator)
        {
            // Baca kemajuan animasi yang sebenarnya dari Animator.
            AnimatorStateInfo current = animator.GetCurrentAnimatorStateInfo(0);
            bool inTransition = animator.IsInTransition(0);
            bool currentIsAttack = current.shortNameHash == attackStateHash;
            bool nextIsAttack = inTransition && animator.GetNextAnimatorStateInfo(0).shortNameHash == attackStateHash;

            if (!attackStateEntered)
            {
                if (attackStartedInSameState)
                {
                    // Serangan diulang dari state yang sama (atack1 -> atack1): state lama masih dimainkan,
                    // jadi "sudah masuk" baru terbukti saat ada transisi ke state itu, atau saat
                    // kemajuan animasinya melompat mundur ke awal (state dimulai ulang).
                    // Tanpa ini, normalizedTime state lama (mis. 0.95) dibaca sebagai serangan baru:
                    // pukulan langsung terpicu tanpa telegraph dan serangan langsung dianggap selesai.
                    if (nextIsAttack || (currentIsAttack && current.normalizedTime < lastAttackNormalized - 0.2f))
                        attackStateEntered = true;
                    else if (currentIsAttack)
                        lastAttackNormalized = current.normalizedTime;
                }
                else if (currentIsAttack || nextIsAttack)
                {
                    attackStateEntered = true;
                }
            }

            if (!attackStateEntered)
            {
                // Animator belum masuk ke state serangan; menyerah kalau terlalu lama
                // (biasanya karena transisi Any State -> atack belum dibuat).
                progress = 0f;
                if (attackElapsed > 0.5f)
                {
                    Debug.LogWarning("[EnemyAI] Animator tidak masuk ke state 'atack" + (attackIndex + 1) +
                                     "'. Periksa transisi Any State -> atack (condition Attack + AttackIndex). " +
                                     "Kalau serangan yang sama diulang beruntun, centang juga Can Transition To Self pada transisi itu.", this);
                    finished = true;
                }
            }
            else
            {
                // Selama transisi MASUK ke state serangan, kemajuan dianggap 0 (state lama belum dihitung).
                progress = nextIsAttack ? 0f : (currentIsAttack ? current.normalizedTime : 1f);
                if (!currentIsAttack && !nextIsAttack) finished = true;   // sudah pindah ke state lain
            }
        }
        else
        {
            // Cadangan berbasis waktu.
            progress = attackElapsed / Mathf.Max(fallbackAttackDuration, 0.1f);
        }

        // Mengikuti pemain hanya di awal serangan (telegraph), setelah itu arah dikunci
        // supaya pemain punya waktu untuk dodge atau parry.
        if (progress < trackPlayerUntil && target != null)
            RotateToward(target.position - transform.position, dt);

        // Battalkan serangan kalau pemain sudah keluar jangkauan dan pukulan belum terjadi.
        // Dicek sebelum momen pukulan supaya tidak ada bug urutan di frame yang sama:
        // pemain menjauh dan hitMoment terjadi bersamaan.
        //
        // Kalau pukulan SUDAH terjadi (attackHitFired), serangan dibiarkan selesai.
        // Menghentikan ayunan di tengah jalan terlihat aneh, dan biasanya membiarkan
        // musuh "makan" damage tanpa efek apa pun.
        if (ShouldCancelAttack(progress, distance))
        {
            CancelAttack(targetAlive, distance);
            return;
        }

        // Momen pukulan.
        if (!attackHitFired && progress >= hitMoment)
        {
            attackHitFired = true;
            onAttackHit.Invoke();
        }

        if (finished || progress >= attackEndAt)
            EndAttack(targetAlive);
    }

    /// <summary>
    /// True kalau serangan yang sedang berjalan layak dibatalkan: belum ada pukulan
    /// dan pemain sudah terlalu jauh.
    /// </summary>
    private bool ShouldCancelAttack(float progress, float distance)
    {
        if (!cancelAttackIfOutOfRange) return false;
        if (attackHitFired) return false;                  // pukulan sudah terjadi: biarkan selesai
        // Damage instan selalu menyebabkan attackHitFired == true sejak serangan dimulai,
        // jadi baris di atas sudah menutup kasus ini. Pengecekan eksplisit berikut
        // berjaga-jaga kalau flag entah bagaimana tidak terpasang.
        if (instantDamageOnAttackStart) return false;      // damage sudah masuk: serangan tidak boleh dibatalkan
        if (progress >= hitMoment) return false;           // animasi sudah sampai titik pukulan
        if (target == null) return true;                   // target hilang / mati di tengah serangan
        if (distance > attackRange + cancelRangeLeeway) return true;
        return false;
    }

    /// <summary>
    /// Membatalkan serangan yang belum mengenai apa pun: keluar dari animasi serangan,
    /// kembali mengejar (atau berjaga kalau target sudah terlalu jauh), dan diberi
    /// jeda antar serangan yang lebih pendek supaya tidak molasses.
    /// </summary>
    private void CancelAttack(bool targetAlive, float distance)
    {
        // Trigger Attack dibersihkan supaya tidak "nyangkut": kalau tidak, transisi
        // ke state serangan berikutnya bisa langsung terpicu ulang oleh trigger lama.
        if (animator != null)
        {
            animator.ResetTrigger(AttackHash);
            animator.SetFloat(SpeedHash, 0f, 0.1f, 0f);
        }

        attackHitFired = true;      // tandai supaya event onAttackHit tidak terpanggil sisa-sisa
        attackStateEntered = false;
        attackDrivenByAnimator = false;
        attackElapsed = 0f;

        // Target sudah menjauh: kembali berjaga supaya musuh tidak mengejar ke tempat
        // yang tidak terlihat. Ini mengikuti aturan jarak lepas (loseRange).
        bool targetTooFar = distance > loseRange;
        state = (!targetAlive || targetTooFar) ? EnemyState.Idle : EnemyState.Chase;

        // Cooldown diperpendek: gagal menjangkau pemain tidak sepadan dengan menunggu
        // Attack Cooldown penuh.
        attackCooldownTimer = attackCooldown * cancelledAttackCooldownScale;

        ReturnToLocomotion();
    }

    /// <summary>
    /// Memaksa Animator keluar dari state serangan langsung ke state gerak.
    /// ResetTrigger saja belum tentu cukup, karena state atack bisa sedang di-transition
    /// dan tetap tampil sampai transisi selesai.
    /// </summary>
    private void ReturnToLocomotion()
    {
        if (animator == null) return;

        // Nama state dari Inspector; kalau tidak ada, coba beberapa nama yang umum.
        string[] candidates = { locomotionStateName, "walk", "idle" };

        foreach (string name in candidates)
        {
            if (string.IsNullOrEmpty(name)) continue;

            int hash = Animator.StringToHash(name);
            if (!animator.HasState(0, hash)) continue;

            // CrossFade (bukan Play) supaya tidak ada lompatan pose mendadak saat serangan dibatalkan.
            animator.CrossFadeInFixedTime(hash, 0.1f);
            return;
        }

        // Tidak ada state gerak yang cocok: andalkan transisi Attack trigger -> locomotion
        // yang sudah dibuat di Animator Controller.
        Debug.LogWarning("[EnemyAI] Tidak ada state '" + locomotionStateName + "' / 'walk' / 'idle' di layer 0. " +
                         "Serangan yang dibatalkan mungkin tidak langsung kembali ke animasi gerak.", this);
    }

    private void EndAttack(bool targetAlive)
    {
        attackCooldownTimer = attackCooldown;
        state = targetAlive ? EnemyState.Chase : EnemyState.Idle;
    }

    // ============================================================
    //  5. STAGGER
    // ============================================================
    private void TickStagger(bool targetAlive, float dt)
    {
        StopAgent();

        staggerTimer -= dt;
        if (staggerTimer <= 0f)
        {
            // Trigger Hit dibersihkan. Musuh bisa terkena pukulan berkali-kali selama stagger, dan
            // kalau transisi Any State -> gethit tidak boleh ke dirinya sendiri, trigger tersisa akan
            // memutar gethit LAGI begitu keluar dari state itu ("kedutan hantu" setelah stagger selesai).
            if (animator != null) animator.ResetTrigger(HitHash);

            state = targetAlive ? EnemyState.Chase : EnemyState.Idle;
        }
    }

    // ============================================================
    //  GERAK & ROTASI (UTILITAS)
    // ============================================================
    private void StopAgent()
    {
        if (agent == null || !agent.enabled || !agent.isOnNavMesh) return;

        agent.isStopped = true;
        agent.velocity = Vector3.zero;
    }

    private void RotateToward(Vector3 worldDirection, float dt)
    {
        worldDirection.y = 0f;
        if (worldDirection.sqrMagnitude < 0.0001f) return;

        Quaternion targetRotation = Quaternion.LookRotation(worldDirection.normalized, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRotation, turnSpeed * dt);
    }

    /// <summary>Jarak mendatar (abaikan tinggi) ke sebuah titik.</summary>
    private float FlatDistance(Vector3 point)
    {
        Vector3 delta = point - transform.position;
        delta.y = 0f;
        return delta.magnitude;
    }

    /// <summary>Sudut (derajat) antara arah hadap musuh dan arah ke pemain.</summary>
    private float AngleToTarget()
    {
        if (target == null) return 180f;

        Vector3 toTarget = target.position - transform.position;
        toTarget.y = 0f;
        if (toTarget.sqrMagnitude < 0.0001f) return 0f;

        return Vector3.Angle(transform.forward, toTarget);
    }

    private void CheckNavMesh()
    {
        if (agent == null || agent.isOnNavMesh || warnedNoNavMesh) return;

        warnedNoNavMesh = true;
        Debug.LogWarning("[EnemyAI] NavMeshAgent tidak berada di atas NavMesh, jadi musuh tidak akan bergerak. " +
                         "Bake NavMesh dulu (tambahkan komponen NavMesh Surface pada Plane lalu klik Bake) " +
                         "dan pastikan musuh ditaruh di atas permukaan yang sudah di-bake.", this);
    }

    // ============================================================
    //  ANIMATOR
    // ============================================================
    private void PushToAnimator(float dt)
    {
        if (animator == null) return;

        float speed = 0f;
        if (state != EnemyState.Dead && agent != null && agent.enabled)
            speed = agent.velocity.magnitude;

        animator.SetFloat(SpeedHash, NormalizeSpeed(speed), 0.1f, dt);
    }

    /// <summary>
    /// Kecepatan nyata (m/s) menjadi nilai 0..1 untuk parameter Animator "Speed":
    /// diam = 0, jalan = 0.5, lari = 1 (sama dengan konvensi pada pemain).
    /// </summary>
    private float NormalizeSpeed(float speed)
    {
        if (speed <= 0.01f) return 0f;

        if (speed <= walkSpeed)
            return 0.5f * (speed / Mathf.Max(walkSpeed, 0.01f));

        float runRange = Mathf.Max(runSpeed - walkSpeed, 0.01f);
        return Mathf.Clamp01(0.5f + 0.5f * (speed - walkSpeed) / runRange);
    }

    /// <summary>Cari panjang klip (detik) di Animator Controller berdasarkan kata kunci nama klip.</summary>
    private float FindClipLength(string keyword, float fallback)
    {
        if (animator == null || animator.runtimeAnimatorController == null) return fallback;

        foreach (AnimationClip clip in animator.runtimeAnimatorController.animationClips)
        {
            if (clip != null && clip.name.IndexOf(keyword, System.StringComparison.OrdinalIgnoreCase) >= 0)
                return clip.length;
        }
        return fallback;
    }

    /// <summary>Memastikan Animator musuh siap: controller terisi dan semua parameter ada.</summary>
    private void ValidateAnimatorSetup()
    {
        if (animator == null)
        {
            Debug.LogError("[EnemyAI] Komponen Animator tidak ditemukan pada musuh ini atau anak-anaknya. " +
                           "Drag objek yang punya Animator ke kolom 'Animator' di Inspector.", this);
            return;
        }

        if (animator.runtimeAnimatorController == null)
        {
            Debug.LogError("[EnemyAI] Kolom 'Controller' pada komponen Animator musuh masih kosong. " +
                           "Isi dengan Animator Controller musuh.", this);
            return;
        }

        string[] required = { "Speed", "Attack", "AttackIndex", "Hit", "Die", "Roar" };

        var existing = new System.Collections.Generic.HashSet<string>();
        foreach (AnimatorControllerParameter p in animator.parameters)
            existing.Add(p.name);

        var missing = new System.Collections.Generic.List<string>();
        foreach (string paramName in required)
            if (!existing.Contains(paramName)) missing.Add(paramName);

        if (missing.Count > 0)
        {
            Debug.LogError("[EnemyAI] Parameter Animator musuh berikut belum ada: " + string.Join(", ", missing) +
                           "\nTambahkan di tab Parameters pada jendela Animator (nama harus sama persis).", this);
        }
    }

    // ============================================================
    //  API PUBLIK (dipakai sistem damage di langkah berikutnya)
    // ============================================================
    /// <summary>
    /// Membuat musuh stagger (terkunci dan memainkan gethit). Membatalkan serangan yang sedang berjalan.
    /// duration &lt;= 0 memakai Stagger Duration dari Inspector.
    /// </summary>
    public void Stagger(float duration = -1f)
    {
        if (state == EnemyState.Dead) return;

        staggerTimer = duration > 0f ? duration : staggerDuration;
        state = EnemyState.Stagger;
        StopAgent();

        if (animator != null)
        {
            animator.ResetTrigger(AttackHash);
            animator.ResetTrigger(RoarHash);
            animator.SetTrigger(HitHash);
        }
    }

    /// <summary>Membunuh musuh: berhenti total, memainkan death, dan memanggil event onDeath.</summary>
    public void Die()
    {
        if (state == EnemyState.Dead) return;

        state = EnemyState.Dead;
        StopAgent();
        if (agent != null) agent.enabled = false;   // agent dimatikan supaya mayat tidak bergeser

        if (animator != null)
        {
            animator.ResetTrigger(AttackHash);
            animator.ResetTrigger(HitHash);
            animator.ResetTrigger(RoarHash);
            animator.SetFloat(SpeedHash, 0f);
            animator.SetTrigger(DieHash);
        }

        if (disableCollidersOnDeath)
        {
            foreach (Collider col in GetComponentsInChildren<Collider>())
                col.enabled = false;
        }

        onDeath.Invoke();
    }

    // Menu uji lewat Inspector (klik kanan judul komponen saat Play Mode).
    [ContextMenu("Test: Stagger")]
    private void TestStagger() { Stagger(); }

    [ContextMenu("Test: Die")]
    private void TestDie() { Die(); }

    /// <summary>Uji pembatalan serangan tanpa harus menjauh: paksa state Attack lalu batalkan.</summary>
    [ContextMenu("Test: Cancel Attack")]
    private void TestCancelAttack()
    {
        if (state == EnemyState.Dead) return;

        state = EnemyState.Attack;
        attackIndex = 0;
        attackHitFired = false;
        attackStateEntered = false;
        attackElapsed = 0f;
        StopAgent();

        // Jarak sengaja dibuat di luar jangkauan supaya kondisi pembatalan pasti terpenuhi.
        CancelAttack(target != null, attackRange + cancelRangeLeeway + 1f);
    }

    // ============================================================
    //  DEBUG & GIZMO
    // ============================================================
    private void OnGUI()
    {
        if (!showDebugInfo || !Application.isPlaying) return;

        Camera cam = Camera.main;
        if (cam == null) return;

        Vector3 screen = cam.WorldToScreenPoint(transform.position + Vector3.up * 3f);
        if (screen.z <= 0f) return;   // di belakang kamera

        string label = state.ToString();
        if (state == EnemyState.Attack) label += " (atack" + (attackIndex + 1) + ")";

        GUI.Label(new Rect(screen.x - 70f, Screen.height - screen.y - 10f, 160f, 24f), label);
    }

    private void OnDrawGizmosSelected()
    {
        // Kuning = jarak deteksi, abu-abu = jarak lepas kejaran, merah = jarak serang.
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(transform.position, detectionRange);

        Gizmos.color = Color.gray;
        Gizmos.DrawWireSphere(transform.position, loseRange);

        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(transform.position, attackRange);
    }

    // ============================================================
    //  PROPERTY
    // ============================================================
    public EnemyState State => state;
    public bool IsDead => state == EnemyState.Dead;

    /// <summary>Jarak (meter) musuh mulai menyerang. Dipakai EnemyAttack untuk menempatkan titik cek damage.</summary>
    public float AttackRange => attackRange;

    /// <summary>Jeda antar serangan (detik). Berguna untuk mengatur ritme bertarung.</summary>
    public float AttackCooldown => attackCooldown;

    /// <summary>Lama musuh terkunci saat stagger (detik). Dipakai PlayerAttack sebagai default.</summary>
    public float StaggerDuration => staggerDuration;

    /// <summary>Index serangan yang sedang berjalan (0 = atack1, 1 = atack2). Dipakai saat event onAttackHit.</summary>
    public int CurrentAttackIndex => attackIndex;
}