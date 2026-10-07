using UnityEngine;
using UnityEngine.Events;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>Hasil dari PlayerMovement.TakeHit(): memberi tahu penyerang apa yang terjadi.</summary>
public enum HitResult
{
    Hit,         // serangan kena: kurangi HP pemain
    Parried,     // pemain berhasil parry: tidak ada damage, penyerang sebaiknya stagger
    Invincible,  // pemain kebal (i-frame dodge / kebal setelah kena): tidak ada damage
    Dead         // pemain sudah mati: abaikan
}

/// <summary>
/// Pergerakan karakter 3D berbasis CharacterController (WASD, lari, lompat, serang/combo).
/// Dibuat untuk karakter "Crusader tank" dengan Animator Controller bawaannya.
///
/// Parameter Animator yang dikirim (nama harus sama persis, case sensitive):
///   Speed        (Float)   0 = diam, 0.5 = jalan, 1 = lari (sudah di-smooth/damping)
///   Horizontal   (Float)   arah lokal X (-1 = kiri, 1 = kanan)
///   Vertical     (Float)   arah lokal Z (-1 = mundur, 1 = maju)
///   Grounded     (Bool)    sedang menyentuh tanah
///   Jump         (Trigger) dikirim saat tombol Space ditekan
///   Attack       (Trigger) dikirim saat klik kiri
///   AttackIndex  (Int)     0 = atack1, 1 = atack2, 2 = atack3 (combo)
///   Die          (Trigger) dikirim saat karakter mati
///   Dodge        (Trigger) dikirim saat side step dimulai
///   DodgeSpeedMult (Float) pengali kecepatan state 'side step' (diisi otomatis oleh skrip)
///   Hit          (Trigger) dikirim saat karakter terkena serangan (stagger)
///   HitSpeedMult (Float)   pengali kecepatan state 'gethit' (diisi otomatis oleh skrip)
///   ShieldAttack (Trigger) dikirim saat serangan perisai dimulai
///   ShieldAttackSpeedMult (Float) pengali kecepatan state serangan perisai (otomatis)
///   Parry        (Trigger) dikirim saat parry dimulai (state 'battle pose')
///   ParrySpeedMult (Float) pengali kecepatan state parry (otomatis)
///
/// Hyperarmor: saat serangan perisai atau tahap combo terakhir sedang berjalan,
/// pukulan musuh tidak bisa membatalkan serangan dan tidak memicu animasi gethit.
/// Hanya HP yang berkurang. Statusnya dibaca lewat property HasHyperarmor.
///
/// Saran threshold transisi di Animator Controller:
///   idle -> walk : Speed > 0.1      walk -> idle : Speed < 0.1
///   walk -> run  : Speed > 0.55     run  -> walk : Speed < 0.55
///
/// Kontrol:
///   W A S D      : bergerak relatif terhadap arah kamera
///   Shift        : lari
///   Space        : lompat
///   Klik kiri    : serang (tekan berulang untuk combo)
///   Left Ctrl    : side step / dodge
///   Klik kanan   : serangan perisai (shield attack)
///   Q            : parry (tekan tepat sebelum serangan musuh mengenai)
/// </summary>
[RequireComponent(typeof(CharacterController))]
[DisallowMultipleComponent]
public class PlayerMovement : MonoBehaviour
{
    // ============================================================
    //  HASH PARAMETER ANIMATOR (lebih cepat daripada memakai string)
    // ============================================================
    private static readonly int SpeedHash = Animator.StringToHash("Speed");
    private static readonly int HorizontalHash = Animator.StringToHash("Horizontal");
    private static readonly int VerticalHash = Animator.StringToHash("Vertical");
    private static readonly int GroundedHash = Animator.StringToHash("Grounded");
    private static readonly int JumpHash = Animator.StringToHash("Jump");
    private static readonly int AttackHash = Animator.StringToHash("Attack");
    private static readonly int AttackIndexHash = Animator.StringToHash("AttackIndex");
    private static readonly int DieHash = Animator.StringToHash("Die");
    private static readonly int DodgeHash = Animator.StringToHash("Dodge");
    private static readonly int DodgeSpeedMultHash = Animator.StringToHash("DodgeSpeedMult");
    private static readonly int HitHash = Animator.StringToHash("Hit");
    private static readonly int HitSpeedMultHash = Animator.StringToHash("HitSpeedMult");
    private static readonly int ShieldAttackHash = Animator.StringToHash("ShieldAttack");
    private static readonly int ShieldAttackSpeedMultHash = Animator.StringToHash("ShieldAttackSpeedMult");
    private static readonly int ParryHash = Animator.StringToHash("Parry");
    private static readonly int ParrySpeedMultHash = Animator.StringToHash("ParrySpeedMult");

    // ============================================================
    //  REFERENSI
    // ============================================================
    [Header("Referensi")]
    [Tooltip("Animator milik karakter (root / anak). Kalau kosong akan dicari otomatis.")]
    [SerializeField] private Animator animator;

    [Tooltip("Transform kamera untuk gerakan relatif kamera. Kalau kosong dipakai Camera.main.")]
    [SerializeField] private Transform cameraTransform;

    [Tooltip("Matikan Root Motion pada Animator. Gerakan sudah diatur skrip ini lewat CharacterController, " +
             "jadi Root Motion yang aktif bisa membuat karakter diam, tergeser, atau bentrok.")]
    [SerializeField] private bool disableRootMotion = true;

    // ============================================================
    //  KECEPATAN
    // ============================================================
    [Header("Kecepatan")]
    [Tooltip("Kecepatan saat berjalan (m/s). Dikirim ke Animator sebagai Speed = 0.5")]
    [SerializeField, Range(0.1f, 10f)] private float walkSpeed = 2.2f;

    [Tooltip("Kecepatan saat berlari (m/s). Dikirim ke Animator sebagai Speed = 1.0")]
    [SerializeField, Range(0.2f, 20f)] private float runSpeed = 5.5f;

    [Header("Akselerasi & Rotasi")]
    [Tooltip("Seberapa cepat accelerate saat mulai bergerak.")]
    [SerializeField, Range(1f, 60f)] private float acceleration = 22f;

    [Tooltip("Seberapa cepat berhenti saat tombol dilepas.")]
    [SerializeField, Range(1f, 60f)] private float deceleration = 28f;

    [Tooltip("Kecepatan memutar badan ke arah gerak (derajat per detik).")]
    [SerializeField, Range(90f, 1800f)] private float turnSpeed = 900f;

    [Tooltip("Kalau true, badan selalu menghadap arah kamera (gaya strafe / lock-on).")]
    [SerializeField] private bool faceCameraDirection = false;

    // ============================================================
    //  LOMPAT & GRAVITASI
    // ============================================================
    [Header("Lompat & Gravitasi")]
    [Tooltip("Tinggi lompat dalam meter (bukan kecepatan).")]
    [SerializeField, Range(0.2f, 5f)] private float jumpHeight = 1.5f;

    [Tooltip("Gravitasi (harus negatif). -30 sampai -20 biasanya enak untuk game aksi 3D.")]
    [SerializeField, Range(-60f, -1f)] private float gravity = -24f;

    [Tooltip("Kecepatan ditekan ke bawah saat di tanah supaya karakter menempel lantai.")]
    [SerializeField, Range(-20f, -0.5f)] private float groundStickForce = -4f;

    // ============================================================
    //  SERANGAN
    // ============================================================
    [Header("Serangan")]
    [Tooltip("Durasi satu animasi serang (detik). Karakter terkunci selama ini.")]
    [SerializeField, Range(0.1f, 2f)] private float attackDuration = 0.45f;

    [Tooltip("Kalau true, lama kunci serangan mengikuti panjang klip atack1/atack2/atack3 di Animator, " +
             "jadi animasi tidak terpotong saat klik berulang. Attack Duration hanya dipakai kalau klipnya tidak ditemukan.")]
    [SerializeField] private bool useClipLengthForAttack = true;

    [Tooltip("Bagian animasi (0..1) yang harus selesai sebelum serangan berikutnya boleh dimulai. " +
             "1 = animasi tuntas sepenuhnya, 0.85 = boleh disambung di 85% (combo lebih lincah tapi tetap utuh).")]
    [SerializeField, Range(0.3f, 1f)] private float attackUnlockAt = 0.85f;

    [Tooltip("Kalau true, kunci serangan dibuka berdasarkan kemajuan animasi state atack1/atack2/atack3 yang SEDANG berjalan di Animator " +
             "(otomatis mengikuti Speed state dan transisi). Kalau false, atau state-nya tidak ditemukan, dipakai hitungan waktu dari panjang klip.")]
    [SerializeField] private bool useAnimatorStateForAttack = true;

    [Tooltip("Jeda sebelum efek/damage aktif, pas di tengah ayunan senjata.")]
    [SerializeField, Range(0f, 1f)] private float hitDelay = 0.15f;

    [Tooltip("Jumlah stage combo: 1 = hanya atack1, 2 = atack1+atack2, 3 = atack1+atack2+atack3. Isi 0 untuk mematikan serangan.")]
    [SerializeField, Range(0, 5)] private int comboLength = 3;

    [Tooltip("Jeda setelah serangan terakhir sebelum combo di-reset ke atack1.")]
    [SerializeField, Range(0.2f, 2f)] private float comboResetTime = 0.9f;

    [Tooltip("Klik yang ditekan sedikit sebelum animasi selesai akan disimpan lalu dijalankan setelahnya (input buffer).")]
    [SerializeField, Range(0.02f, 0.5f)] private float inputBufferTime = 0.2f;

    [Tooltip("Kecepatan gerak SAAT menyerang (0 = diam, 1 = kecepatan penuh). Tidak memengaruhi gerak biasa.")]
    [SerializeField, Range(0f, 1f)] private float attackMoveScale = 0.15f;

    [Header("Hit / Damage Hook")]
    [Tooltip("Titik acuan efek serang (mis. ujung senjata). Kalau kosong pakai depan karakter + attackRange.")]
    [SerializeField] private Transform hitPoint = null;

    [Tooltip("Jarak efek serang dari karakter kalau hitPoint kosong.")]
    [SerializeField, Range(0.1f, 5f)] private float attackRange = 1.4f;

    [Tooltip("Prefab yang di-spawn saat serangan kena (slash / partikel). Boleh kosong.")]
    [SerializeField] private GameObject hitEffectPrefab = null;

    [SerializeField, Range(0.05f, 2f)] private float hitEffectLifetime = 0.4f;

    [Tooltip("Panggil dari sini: audio swing, partikel, atau cek damage ke musuh (hitbox).")]
    [SerializeField] private UnityEvent onAttackHit = new UnityEvent();

    [Header("Kematian & Respawn")]
    [Tooltip("Dipanggil sekali saat karakter masuk animasi death.")]
    [SerializeField] private UnityEvent onDeath = new UnityEvent();

    [Tooltip("Nama state Animator default (idle) yang dimainkan saat Respawn.")]
    [SerializeField] private string idleStateName = "idle1";

    // ============================================================
    //  INPUT
    // ============================================================
    [Header("Input")]
    [Tooltip("Kalau true, input diabaikan saat kursor tidak terkunci (mis. setelah tekan Escape) atau game di-pause. " +
             "Matikan kalau scene ini tidak memakai CameraController yang mengunci kursor.")]
    [SerializeField] private bool requireLockedCursor = true;

    // ============================================================
    //  STAMINA
    // ============================================================
    [Header("Stamina")]
    [Tooltip("Komponen Stamina pemain. Kalau kosong, dicari otomatis di GameObject ini. " +
             "Kalau komponennya tidak ada sama sekali, semua aksi berjalan tanpa memakai stamina.")]
    [SerializeField] private Stamina stamina;

    [Tooltip("Stamina yang terpakai tiap kali memulai satu serangan combo.")]
    [SerializeField, Min(0f)] private float attackStaminaCost = 15f;

    [Tooltip("Stamina yang terpakai tiap kali memulai serangan perisai (klik kanan).")]
    [SerializeField, Min(0f)] private float shieldAttackStaminaCost = 25f;

    [Tooltip("Stamina yang terpakai tiap kali dodge (side step).")]
    [SerializeField, Min(0f)] private float dodgeStaminaCost = 20f;

    [Tooltip("Stamina yang terkuras tiap detik selama berlari dan bergerak.")]
    [SerializeField, Min(0f)] private float runStaminaPerSecond = 12f;

    [Tooltip("Stamina minimal yang dibutuhkan untuk MULAI berlari. Setelah mulai, berlari terus sampai stamina habis.")]
    [SerializeField, Min(0f)] private float minStaminaToRun = 10f;

    // ============================================================
    //  SIDE STEP (DODGE)
    // ============================================================
    [Header("Side Step (Dodge)")]
    [Tooltip("Durasi total dodge (detik). Klip 'side step' dipercepat otomatis supaya pas dengan durasi ini.")]
    [SerializeField, Range(0.3f, 1.5f)] private float dodgeDuration = 0.7f;

    [Tooltip("Jarak geser total dodge (meter).")]
    [SerializeField, Range(0.5f, 8f)] private float dodgeDistance = 3f;

    [Tooltip("Arah geser relatif badan karakter. Centang = ke kanan, tidak dicentang = ke kiri. " +
             "Sesuaikan dengan arah langkah di klip 'side step'.")]
    [SerializeField] private bool sideStepToRight = true;

    [Tooltip("Detik (dihitung dari awal dodge) kapan kebal (i-frame) mulai aktif.")]
    [SerializeField, Range(0f, 0.5f)] private float invincibleStart = 0.05f;

    [Tooltip("Detik (dihitung dari awal dodge) kapan kebal berakhir.")]
    [SerializeField, Range(0.05f, 1.5f)] private float invincibleEnd = 0.4f;

    [Tooltip("Jeda setelah dodge selesai sebelum dodge bisa dipakai lagi (detik).")]
    [SerializeField, Range(0f, 2f)] private float dodgeCooldown = 0.15f;

    [Tooltip("Kalau true, dodge boleh membatalkan serangan yang sedang berjalan.")]
    [SerializeField] private bool dodgeCancelsAttack = false;

    [Tooltip("Panjang klip 'side step' (detik), dipakai kalau klipnya tidak ditemukan otomatis di Animator Controller.")]
    [SerializeField, Range(0.2f, 5f)] private float fallbackClipLength = 2.458f;

    // ============================================================
    //  GET HIT (STAGGER)
    // ============================================================
    [Header("Get Hit (Stagger)")]
    [Tooltip("Lama karakter terkunci (tidak bisa gerak/serang/dodge) setelah terkena serangan (detik). " +
             "Klip 'gethit' dipercepat/diperlambat otomatis supaya pas dengan durasi ini.")]
    [SerializeField, Range(0.2f, 2f)] private float hitStunDuration = 0.6f;

    [Tooltip("Jarak karakter terdorong menjauh dari penyerang (meter). Isi 0 untuk mematikan knockback.")]
    [SerializeField, Range(0f, 3f)] private float hitKnockbackDistance = 0.8f;

    [Tooltip("Lama kebal setelah terkena serangan, dihitung dari saat kena (detik). " +
             "Mencegah karakter di-stunlock terus-menerus. Harus >= Hit Stun Duration.")]
    [SerializeField, Range(0f, 3f)] private float hitInvincibleTime = 0.9f;

    [Tooltip("Kalau true, badan langsung menghadap penyerang saat kena, supaya animasi gethit terlihat benar.")]
    [SerializeField] private bool faceAttackerOnHit = true;

    [Tooltip("Panjang klip 'gethit' (detik), dipakai kalau klipnya tidak ditemukan otomatis di Animator Controller.")]
    [SerializeField, Range(0.2f, 5f)] private float fallbackHitClipLength = 1f;

    [Tooltip("Dipanggil saat serangan benar-benar mengenai pemain (tidak kebal). Hubungkan ke HP, audio, efek layar.")]
    [SerializeField] private UnityEvent onHit = new UnityEvent();

    // ============================================================
    //  SERANGAN PERISAI (SHIELD ATTACK)
    // ============================================================
    [Header("Serangan Perisai (Shield Attack)")]
    [Tooltip("Durasi total serangan perisai (detik). Karakter terkunci selama ini. " +
             "Klip animasinya dipercepat/diperlambat otomatis supaya pas.")]
    [SerializeField, Range(0.2f, 2f)] private float shieldAttackDuration = 0.8f;

    [Tooltip("Jeda sebelum benturan perisai aktif (detik), pas saat perisai menghantam.")]
    [SerializeField, Range(0f, 1.5f)] private float shieldHitDelay = 0.3f;

    [Tooltip("Titik acuan benturan perisai (mis. objek di perisai). Kalau kosong pakai depan karakter + Shield Attack Range.")]
    [SerializeField] private Transform shieldHitPoint = null;

    [Tooltip("Jarak benturan dari karakter kalau Shield Hit Point kosong.")]
    [SerializeField, Range(0.1f, 5f)] private float shieldAttackRange = 1.2f;

    [Tooltip("Prefab efek saat perisai membentur. Boleh kosong.")]
    [SerializeField] private GameObject shieldHitEffectPrefab = null;

    [Tooltip("Panjang klip serangan perisai (detik), dipakai kalau klipnya tidak ditemukan otomatis di Animator Controller.")]
    [SerializeField, Range(0.2f, 5f)] private float fallbackShieldClipLength = 1f;

    [Tooltip("Dipanggil saat perisai membentur: cek musuh di area, beri damage / stagger, mainkan suara.")]
    [SerializeField] private UnityEvent onShieldAttackHit = new UnityEvent();

    // ============================================================
    //  PARRY (BATTLE POSE)
    // ============================================================
    [Header("Parry (Battle Pose)")]
    [Tooltip("Durasi total parry (detik), termasuk pemulihan. Setelah jendela parry lewat, karakter masih terkunci " +
             "dan rentan sampai durasi ini habis.")]
    [SerializeField, Range(0.3f, 2f)] private float parryDuration = 0.7f;

    [Tooltip("Detik (dari awal parry) kapan jendela parry mulai aktif.")]
    [SerializeField, Range(0f, 1f)] private float parryWindowStart = 0.05f;

    [Tooltip("Detik (dari awal parry) kapan jendela parry berakhir. Makin lebar = makin mudah.")]
    [SerializeField, Range(0.05f, 1.5f)] private float parryWindowEnd = 0.3f;

    [Tooltip("Kalau parry berhasil, sisa pemulihan dipersingkat jadi sekian detik supaya bisa langsung membalas (riposte).")]
    [SerializeField, Range(0f, 0.8f)] private float parrySuccessRecovery = 0.15f;

    [Tooltip("Lama kebal setelah parry berhasil (detik), supaya serangan beruntun tidak langsung menembus.")]
    [SerializeField, Range(0f, 2f)] private float parrySuccessInvincibleTime = 0.4f;

    [Tooltip("Jeda setelah parry selesai sebelum bisa parry lagi (detik). Mencegah spam tombol.")]
    [SerializeField, Range(0f, 3f)] private float parryCooldown = 0.3f;

    [Tooltip("Panjang klip 'battle pose' (detik), dipakai kalau klipnya tidak ditemukan otomatis di Animator Controller.")]
    [SerializeField, Range(0.2f, 5f)] private float fallbackParryClipLength = 1f;

    [Tooltip("Dipanggil saat parry berhasil: mainkan suara 'clang', percikan api, hit-stop, dll.")]
    [SerializeField] private UnityEvent onParrySuccess = new UnityEvent();

    // ============================================================
    //  HYPERARMOR
    // ============================================================
    [Header("Hyperarmor")]
    [Tooltip("Aktifkan Hyperarmor. Saat aktif, serangan yang mengenai pemain TIDAK membatalkan " +
             "serangan yang sedang berjalan dan tidak memicu animasi gethit / stagger. " +
             "Pemain hanya kehilangan HP. Ini yang membuat serangan perisai dan tahap akhir " +
             "combo bisa tetap berjalan sampai selesai walaupun diserang.")]
    [SerializeField] private bool enableHyperarmor = true;

    [Tooltip("Serangan perisai punya Hyperarmor. Matikan centang ini kalau ingin perisai bisa " +
             "dihentikan musuh seperti serangan biasa.")]
    [SerializeField] private bool hyperarmorOnShieldAttack = true;

    [Tooltip("Tahap combo yang punya Hyperarmor. 2 = hanya atack3 (stage ketiga) yang kebal. " +
             "-1 = tidak ada tahap combo yang punya Hyperarmor.")]
    [SerializeField, Range(-1, 4)] private int hyperarmorComboStage = 2;

    [Tooltip("Beri dorongan kecil saat Hyperarmor menahan pukulan, supaya terasa fisik " +
             "tanpa menggeser pemain jauh dari ayunan yang sedang berjalan.")]
    [SerializeField] private bool hyperarmorKnockback = true;

    [Tooltip("Dorongan kecil saat Hyperarmor menahan pukulan (meter). " +
             "0 = tidak ada dorongan sama sekali.")]
    [SerializeField, Range(0f, 1f)] private float hyperarmorKnockbackDistance = 0.15f;

    // ============================================================
    //  ANIMASI
    // ============================================================
    [Header("Animator")]
    [Tooltip("Lama penghalusan nilai Speed agar tidak 'pop' saat mulai/berhenti bergerak.")]
    [SerializeField, Range(0f, 0.5f)] private float speedDampTime = 0.12f;

    [Header("Debug")]
    [Tooltip("Tampilkan info nilai Speed & status input di layar. Berguna saat transisi animasi tidak mau jalan.")]
    [SerializeField] private bool showDebugInfo = false;

    // ============================================================
    //  STATE INTERNAL
    // ============================================================
    private CharacterController controller;

    private Vector3 horizontalVelocity;   // kecepatan horizontal dunia (x/z)
    private float verticalVelocity;       // kecepatan y (gravitasi + lompat)
    private Vector2 moveInput;            // input WASD mentah, -1..1

    private bool isRunning;
    private bool runningWithStamina;     // sedang berlari dengan stamina yang terkuras
    private bool isGrounded;
    private bool isAttacking;
    private bool isDead;
    private bool inputBlocked;            // true kalau input sedang diabaikan (pause / kursor bebas)

    private float attackTimer;            // sisa durasi animasi serang
    private float hitCountdown;           // sisa waktu menuju momen hit
    private bool hitFired;
    private float comboTimer;             // hitung mundur reset combo
    private float bufferTimer;            // hitung mundur input buffer
    private int comboIndex = -1;          // -1 = belum ada combo
    private float jumpGraceTimer;         // paksa Grounded = false sebentar setelah lompat

    private bool isDodging;
    private float dodgeTimer;             // waktu berjalan sejak dodge dimulai
    private float dodgeCooldownTimer;     // sisa jeda sebelum dodge berikutnya
    private Vector3 dodgeDirection;       // arah geser dunia (dikunci selama dodge)
    private float dodgeClipLength;        // panjang klip 'side step' (detik)

    private bool isStunned;               // sedang stagger setelah terkena serangan
    private float hitTimer;               // waktu berjalan sejak terkena serangan
    private float hitGraceTimer;          // sisa waktu kebal setelah terkena serangan
    private Vector3 hitKnockbackDirection;// arah dorongan (menjauh dari penyerang)
    private float hitClipLength;          // panjang klip 'gethit' (detik)

    private bool isShieldAttack;          // serangan yang sedang berjalan adalah serangan perisai
    private bool bufferedShield;          // input yang tersimpan di buffer adalah serangan perisai
    private float shieldClipLength;       // panjang klip serangan perisai (detik)
    private readonly float[] comboClipLengths = new float[5];   // panjang klip atack1..atack5 (detik, -1 = tidak ditemukan)
    private int attackStateHash;          // hash nama state serangan combo yang sedang dimainkan (atack1/2/3)
    private bool attackDrivenByAnimator;  // kunci serangan dibuka oleh kemajuan animasi, bukan timer
    private bool attackStateEntered;      // Animator sudah masuk ke state serangan
    private float attackElapsed;          // waktu sejak serangan combo dimulai

    private bool isParrying;
    private float parryTimer;             // waktu berjalan sejak parry dimulai
    private float parryCooldownTimer;     // sisa jeda sebelum parry berikutnya
    private float parryClipLength;        // panjang klip 'battle pose' (detik)

    // Status Hyperarmor disimpan lewat property HasHyperarmor (lihat bagian PROPERTY).
    // Nilainya selalu disegarkan oleh RefreshHyperarmor() setiap frameTickAttack().

    // ============================================================
    //  UNITY LIFECYCLE
    // ============================================================
    private void Reset()
    {
        // Dipanggil saat komponen pertama kali ditambahkan lewat Inspector.
        animator = GetComponentInChildren<Animator>();
        controller = GetComponent<CharacterController>();

        Camera cam = Camera.main;
        if (cam != null) cameraTransform = cam.transform;
    }

    private void OnValidate()
    {
        // Jaga nilai Inspector tetap masuk akal.
        runSpeed = Mathf.Max(runSpeed, walkSpeed + 0.1f);   // lari harus lebih cepat dari jalan
        gravity = Mathf.Min(gravity, -0.1f);               // gravitasi positif membuat lompat jadi NaN
        invincibleEnd = Mathf.Max(invincibleEnd, invincibleStart + 0.01f);
        hitInvincibleTime = Mathf.Max(hitInvincibleTime, hitStunDuration);   // kebal minimal selama stagger
        parryWindowEnd = Mathf.Max(parryWindowEnd, parryWindowStart + 0.01f);
        parryDuration = Mathf.Max(parryDuration, parryWindowEnd);           // jendela parry harus muat di durasi
    }

    private void Awake()
    {
        controller = GetComponent<CharacterController>();

        // Stamina opsional: tanpa komponen ini semua aksi berjalan seperti biasa tanpa biaya.
        if (stamina == null) stamina = GetComponent<Stamina>();

        if (animator == null)
            animator = GetComponentInChildren<Animator>();

        if (animator != null && disableRootMotion)
            animator.applyRootMotion = false;

        if (cameraTransform == null)
        {
            Camera cam = Camera.main != null ? Camera.main : FindAnyObjectByType<Camera>();
            if (cam != null) cameraTransform = cam.transform;
        }

        dodgeClipLength = FindClipLength("side step", fallbackClipLength);

        // Nama klip bisa "gethit" atau "get hit".
        hitClipLength = FindClipLength("gethit", -1f);
        if (hitClipLength < 0f) hitClipLength = FindClipLength("get hit", fallbackHitClipLength);

        shieldClipLength = FindClipLength(new[] { "atack shield", "atack_shield", "attack shield", "shield" }, fallbackShieldClipLength);
        parryClipLength = FindClipLength(new[] { "battle poze", "battle pose", "battle" }, fallbackParryClipLength);

        // Panjang klip combo (atack1, atack2, ...) supaya kunci serangan tidak memotong animasi.
        for (int i = 0; i < comboClipLengths.Length; i++)
            comboClipLengths[i] = FindClipLength(new[] { "atack" + (i + 1), "attack" + (i + 1) }, -1f);

        ValidateAnimatorSetup();
    }

    /// <summary>
    /// Memastikan Animator siap menerima nilai dari skrip ini. Tanpa ini, kesalahan
    /// (controller kosong / parameter typo) hanya membuat karakter T-pose tanpa penjelasan.
    /// </summary>
    private void ValidateAnimatorSetup()
    {
        if (animator == null)
        {
            Debug.LogError(
                "[PlayerMovement] Komponen Animator tidak ditemukan pada GameObject ini atau anak-anaknya. " +
                "Drag objek yang punya Animator ke kolom 'Animator' di Inspector.", this);
            return;
        }

        if (animator.runtimeAnimatorController == null)
        {
            Debug.LogError(
                "[PlayerMovement] Kolom 'Controller' pada komponen Animator masih kosong. " +
                "Isi dengan 'Crusader tank Animator Controller'.", this);
            return;
        }

        string[] required =
        {
            "Speed", "Horizontal", "Vertical", "Grounded",
            "Jump", "Attack", "AttackIndex", "Die", "Dodge", "DodgeSpeedMult", "Hit", "HitSpeedMult",
            "ShieldAttack", "ShieldAttackSpeedMult", "Parry", "ParrySpeedMult"
        };

        var existing = new System.Collections.Generic.HashSet<string>();
        foreach (AnimatorControllerParameter p in animator.parameters)
            existing.Add(p.name);

        var missing = new System.Collections.Generic.List<string>();
        foreach (string paramName in required)
            if (!existing.Contains(paramName)) missing.Add(paramName);

        if (missing.Count > 0)
        {
            Debug.LogError(
                "[PlayerMovement] Parameter Animator berikut belum ada: " + string.Join(", ", missing) +
                "\nTambahkan di tab Parameters pada jendela Animator (nama harus sama persis).", this);
        }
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

    /// <summary>Versi beberapa kata kunci: dicoba berurutan, yang pertama cocok dipakai.</summary>
    private float FindClipLength(string[] keywords, float fallback)
    {
        foreach (string keyword in keywords)
        {
            float length = FindClipLength(keyword, -1f);
            if (length >= 0f) return length;
        }
        return fallback;
    }

    private void Start()
    {
        if (animator == null) return;

        // Mulai dari kondisi netral.
        animator.SetFloat(SpeedHash, 0f);
        animator.SetFloat(HorizontalHash, 0f);
        animator.SetFloat(VerticalHash, 0f);
        animator.SetBool(GroundedHash, true);
        animator.SetInteger(AttackIndexHash, 0);
        animator.ResetTrigger(JumpHash);
        animator.ResetTrigger(AttackHash);
        animator.ResetTrigger(DieHash);
        animator.ResetTrigger(DodgeHash);
        animator.SetFloat(DodgeSpeedMultHash, 1f);
        animator.ResetTrigger(HitHash);
        animator.SetFloat(HitSpeedMultHash, 1f);
        animator.ResetTrigger(ShieldAttackHash);
        animator.SetFloat(ShieldAttackSpeedMultHash, 1f);
        animator.ResetTrigger(ParryHash);
        animator.SetFloat(ParrySpeedMultHash, 1f);
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        jumpGraceTimer -= dt;      // hitung mundur masa tunggu setelah lompat
        dodgeCooldownTimer -= dt;  // hitung mundur jeda antar dodge
        hitGraceTimer -= dt;       // hitung mundur kebal setelah terkena serangan
        parryCooldownTimer -= dt;  // hitung mundur jeda antar parry

        if (isDead)
        {
            // Karakter mati: tidak ada input, hanya melambat dan tetap terkena gravitasi.
            horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, Vector3.zero, deceleration * dt);
            ApplyGravityAndMove(dt);
            PushToAnimator(dt);
            return;
        }

        ReadInput();

        // Segarkan Hyperarmor sebelum TickAttack, karena TakeHit() bisa dipanggil dari
        // event musuh pada frame yang sama dengan frame saat serangan dimulai.
        // Kalau baru disegarkan di akhir TickAttack(), satu frame pertama serangan
        // bisa lolos tanpa Hyperarmor.
        RefreshHyperarmor();
        TickAttack(dt);

        if (isStunned) TickStun(dt);     // saat stagger, semua kontrol dikunci
        else if (isDodging) TickDodge(dt);    // saat dodge, gerak biasa dikunci
        else if (isParrying) TickParry(dt);    // saat parry, berdiri di tempat
        else TickMovement(dt);

        PushToAnimator(dt);
    }

    // ============================================================
    //  1. INPUT  (mendukung Input System baru DAN Input Manager lama)
    // ============================================================
    private void ReadInput()
    {
        moveInput = Vector2.zero;
        bool jumpPressed = false;
        bool attackPressed = false;
        bool dodgePressed = false;
        bool shieldPressed = false;
        bool parryPressed = false;

        // Saat pause / kursor bebas, semua input diabaikan supaya klik di UI
        // atau di jendela Editor tidak membuat karakter menyerang atau berjalan.
        inputBlocked = requireLockedCursor &&
                       (Time.timeScale <= 0f || Cursor.lockState != CursorLockMode.Locked);

        if (!inputBlocked)
        {
#if ENABLE_INPUT_SYSTEM
            // --- Input System Package ---
            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) moveInput.y += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) moveInput.y -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) moveInput.x += 1f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) moveInput.x -= 1f;

                isRunning = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
                jumpPressed = kb.spaceKey.wasPressedThisFrame;
                dodgePressed = kb.leftCtrlKey.wasPressedThisFrame;
                parryPressed = kb.qKey.wasPressedThisFrame;
            }

            Mouse mouse = Mouse.current;
            if (mouse != null)
            {
                attackPressed = mouse.leftButton.wasPressedThisFrame;
                shieldPressed = mouse.rightButton.wasPressedThisFrame;
            }

#elif ENABLE_LEGACY_INPUT_MANAGER
            // --- Input Manager lama ---
            moveInput     = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
            isRunning     = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            jumpPressed   = Input.GetButtonDown("Jump");
            dodgePressed  = Input.GetKeyDown(KeyCode.LeftControl);
            parryPressed  = Input.GetKeyDown(KeyCode.Q);
            attackPressed = Input.GetMouseButtonDown(0);
            shieldPressed = Input.GetMouseButtonDown(1);
#else
            Debug.LogWarning("[PlayerMovement] Tidak ada Input Handler aktif. Buka Edit > Project Settings > Player > Active Input Handling.");
#endif
        }
        else
        {
            isRunning = false;
        }

        // Batasi diagonal agar tidak lebih cepat (1,1 -> 0.707,0.707).
        moveInput = Vector2.ClampMagnitude(moveInput, 1f);

        // ---- Lompat ----
        if (jumpPressed) TryJump();

        // ---- Side step ----
        if (dodgePressed) TryDodge();

        // ---- Parry ----
        if (parryPressed) TryParry();

        // ---- Buffer input serang ----
        bufferTimer = Mathf.Max(0f, bufferTimer - Time.deltaTime);
        // Input terakhir yang ditekan menang: klik kiri = serangan biasa, klik kanan = serangan perisai.
        if (attackPressed) { bufferTimer = inputBufferTime; bufferedShield = false; }
        if (shieldPressed) { bufferTimer = inputBufferTime; bufferedShield = true; }
    }

    private void TryJump()
    {
        if (!controller.isGrounded) return;
        if (isAttacking) return;
        if (isDodging) return;
        if (isStunned) return;
        if (isParrying) return;

        // v = sqrt(2 * g * h)  -> menghasilkan tinggi lompat persis jumpHeight.
        verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
        jumpGraceTimer = 0.15f;    // Grounded dipaksa false 0.15 detik supaya animasi jump sempat main

        if (animator != null) animator.SetTrigger(JumpHash);
    }

    // ============================================================
    //  2. SERANGAN / COMBO
    // ============================================================
    private void TickAttack(float dt)
    {
        attackTimer -= dt;
        comboTimer -= dt;

        // Momen hit (tengah animasi).
        if (isAttacking && !hitFired)
        {
            hitCountdown -= dt;
            if (hitCountdown <= 0f)
            {
                hitFired = true;
                if (isShieldAttack) FireShieldHit();
                else FireHit();
            }
        }

        // Serangan combo yang dikunci oleh animasi: buka kunci saat animasi cukup maju.
        if (isAttacking && !isShieldAttack && attackDrivenByAnimator && animator != null)
            UpdateAnimatorDrivenAttackLock(dt);

        if (attackTimer <= 0f)
        {
            isAttacking = false;
            isShieldAttack = false;
        }

        // Hyperarmor selalu mengikuti keberadaan serangan yang sedang berjalan,
        // jadi langsung dimatikan kalau serangan baru saja selesai atau batal.
        RefreshHyperarmor();

        // Kalau combo sudah lama tidak dipakai, mulai dari atack1 lagi.
        if (comboTimer <= 0f && !isAttacking)
            comboIndex = -1;

        // Ada input serang tersimpan di buffer -> jalankan.
        // Antrean baru dijalankan kalau karakter bebas. Tanpa pengecekan ini, klik yang masuk saat
        // dodge / stagger / parry langsung terbuang padahal seharusnya menunggu di buffer.
        bool busy = isDodging || isStunned || isParrying;
        if (!isAttacking && !busy && bufferTimer > 0f)
        {
            bufferTimer = 0f;
            if (bufferedShield) PerformShieldAttack();
            else PerformAttack();
        }
    }

    /// <summary>Mulai satu serangan. Bisa dipanggil dari UI / Animation Event juga.</summary>
    public void PerformAttack()
    {
        if (isDead) return;
        if (isAttacking) return;      // serangan tidak boleh menimpa dirinya sendiri
        if (isDodging) return;        // tidak bisa menyerang saat dodge (input tetap masuk buffer)
        if (isStunned) return;        // tidak bisa menyerang saat stagger (input tetap masuk buffer)
        if (isParrying) return;       // tidak bisa menyerang saat parry (input tetap masuk buffer)
        if (comboLength <= 0) return; // serangan dimatikan

        // Stamina: serangan tidak dimulai kalau stamina kurang (bar stamina berkedip sebagai tanda).
        if (!SpendStamina(attackStaminaCost)) return;

        comboIndex = (comboIndex + 1) % comboLength;
        // Lama kunci serangan (cadangan berbasis waktu): ikuti panjang klip.
        float lockTime = attackDuration;
        if (useClipLengthForAttack && comboIndex < comboClipLengths.Length && comboClipLengths[comboIndex] > 0f)
            lockTime = comboClipLengths[comboIndex] * attackUnlockAt;

        // Kalau state serangan ada di Animator, kunci dibuka oleh kemajuan animasi yang sebenarnya,
        // jadi tidak ada lagi selisih antara timer script dan animasi yang terlihat.
        attackDrivenByAnimator = false;
        if (useAnimatorStateForAttack && animator != null)
        {
            int stateHash = Animator.StringToHash("atack" + (comboIndex + 1));
            if (!animator.HasState(0, stateHash))
                stateHash = Animator.StringToHash("attack" + (comboIndex + 1));

            if (animator.HasState(0, stateHash))
            {
                attackDrivenByAnimator = true;
                attackStateHash = stateHash;
                attackStateEntered = false;
                attackElapsed = 0f;
            }
        }

        if (attackDrivenByAnimator)
        {
            attackTimer = 5f;               // batas aman saja; kunci dibuka lebih awal oleh animasi
            comboTimer = comboResetTime;   // dihitung ulang tepat saat kunci dibuka
        }
        else
        {
            // Jendela combo dihitung dari SELESAINYA serangan (kunci serangan + comboResetTime).
            comboTimer = lockTime + comboResetTime;
            attackTimer = lockTime;
        }
        hitCountdown = hitDelay;
        hitFired = false;
        isAttacking = true;
        isShieldAttack = false;

        if (animator != null)
        {
            // Index dulu, baru trigger, supaya Animator memilih atack1 / atack2 / atack3 yang benar.
            animator.SetInteger(AttackIndexHash, comboIndex);
            animator.SetTrigger(AttackHash);
        }
    }

    /// <summary>
    /// Membuka kunci serangan combo berdasarkan kemajuan animasi state atack yang sedang dimainkan.
    /// Dibuka saat normalizedTime state mencapai attackUnlockAt, atau saat Animator sudah pindah ke state lain.
    /// </summary>
    private void UpdateAnimatorDrivenAttackLock(float dt)
    {
        attackElapsed += dt;

        AnimatorStateInfo current = animator.GetCurrentAnimatorStateInfo(0);
        bool inTransition = animator.IsInTransition(0);
        bool currentIsAttack = current.shortNameHash == attackStateHash;
        bool nextIsAttack = inTransition && animator.GetNextAnimatorStateInfo(0).shortNameHash == attackStateHash;

        if (currentIsAttack || nextIsAttack) attackStateEntered = true;

        // Animator belum sempat masuk ke state serangan: tunggu sebentar, lalu menyerah
        // supaya karakter tidak terkunci selamanya (mis. transisi Any State -> atack belum dibuat).
        if (!attackStateEntered)
        {
            if (attackElapsed > 0.5f) attackTimer = 0f;
            return;
        }

        bool finished = currentIsAttack
            ? current.normalizedTime >= attackUnlockAt   // animasi sudah cukup maju
            : !nextIsAttack;                              // sudah pindah ke state lain (mis. kembali ke idle)

        if (finished)
        {
            attackTimer = 0f;               // buka kunci serangan
            comboTimer = comboResetTime;    // jendela combo mulai dihitung dari sekarang
        }
    }

    private void FireHit()
    {
        Vector3 position = hitPoint != null
            ? hitPoint.position
            : transform.position + transform.forward * attackRange;

        if (hitEffectPrefab != null)
        {
            GameObject fx = Instantiate(hitEffectPrefab, position, Quaternion.LookRotation(transform.forward));
            Destroy(fx, hitEffectLifetime);
        }

        // Tempat paling umum untuk memanggil sistem damage / audio / partikel.
        onAttackHit.Invoke();
    }

    /// <summary>
    /// Menghitung ulang status Hyperarmor dari serangan yang sedang berjalan.
    /// Dipanggil setiap frame dari TickAttack, jadi tidak ada flag yang bisa
    /// tertinggal nyala setelah serangan selesai atau dibatalkan.
    ///
    /// Hyperarmor aktif kalau:
    ///   - Enable Hyperarmor dicentang, dan
    ///   - sedang menyerang (isAttacking), dan
    ///   - serangan itu salah satu yang ditandai punya armor:
    ///       * serangan perisai        (kalau Hyperarmor On Shield Attack aktif)
    ///       * tahap combo tertentu    (kalau tahapnya >= Hyperarmor Combo Stage)
    /// </summary>
    private void RefreshHyperarmor()
    {
        HasHyperarmor = false;

        if (!enableHyperarmor || !isAttacking || isDead) return;

        if (isShieldAttack)
        {
            HasHyperarmor = hyperarmorOnShieldAttack;
            return;
        }

        if (hyperarmorComboStage >= 0 && comboIndex >= hyperarmorComboStage)
            HasHyperarmor = true;
    }

    // ============================================================
    //  2b. SIDE STEP (DODGE)
    // ============================================================
    private void TryDodge()
    {
        if (isDead || isDodging || isStunned || isParrying) return;
        if (dodgeCooldownTimer > 0f) return;
        if (!controller.isGrounded) return;

        // Kalau dodge tidak boleh membatalkan serangan yang berjalan, berhenti di sini sebelum stamina terpakai.
        if (isAttacking && !dodgeCancelsAttack) return;

        // Stamina: dibayar SEBELUM serangan dibatalkan, supaya dodge yang gagal tidak merusak serangan.
        if (!SpendStamina(dodgeStaminaCost)) return;

        if (isAttacking)
        {
            if (!dodgeCancelsAttack) return;

            // Batalkan serangan yang sedang berjalan.
            isAttacking = false;
            isShieldAttack = false;
            attackTimer = 0f;
            bufferTimer = 0f;
            if (animator != null)
            {
                animator.ResetTrigger(AttackHash);
                animator.ResetTrigger(ShieldAttackHash);
            }
        }

        isDodging = true;
        dodgeTimer = 0f;

        // Arah geser dikunci saat dodge dimulai (relatif badan karakter).
        Vector3 side = transform.right;
        side.y = 0f;
        dodgeDirection = side.normalized * (sideStepToRight ? 1f : -1f);

        if (animator != null)
        {
            // Percepat klip supaya durasinya sama dengan dodgeDuration.
            animator.SetFloat(DodgeSpeedMultHash, dodgeClipLength / dodgeDuration);
            animator.SetTrigger(DodgeHash);
        }
    }

    private void TickDodge(float dt)
    {
        dodgeTimer += dt;
        float t = Mathf.Clamp01(dodgeTimer / dodgeDuration);

        // Kecepatan turun linear dari 2x rata-rata sampai 0, jadi total jarak = dodgeDistance
        // dan gerakan terasa meluncur cepat lalu mengerem.
        float speed = 2f * dodgeDistance / dodgeDuration * (1f - t);
        horizontalVelocity = dodgeDirection * speed;

        // Badan tidak diputar selama dodge (arah hadap terkunci).
        ApplyGravityAndMove(dt);

        if (dodgeTimer >= dodgeDuration)
        {
            isDodging = false;
            dodgeCooldownTimer = dodgeCooldown;
            horizontalVelocity = Vector3.zero;
        }
    }

    // ============================================================
    //  2c. GET HIT (STAGGER)
    // ============================================================
    private void TickStun(float dt)
    {
        hitTimer += dt;
        float t = Mathf.Clamp01(hitTimer / hitStunDuration);

        // Dorongan menurun linear sampai 0, jadi total jarak = hitKnockbackDistance.
        float speed = 2f * hitKnockbackDistance / hitStunDuration * (1f - t);
        horizontalVelocity = hitKnockbackDirection * speed;

        // Badan tidak diputar dan tidak ada input selama stagger.
        ApplyGravityAndMove(dt);

        if (hitTimer >= hitStunDuration)
        {
            isStunned = false;
            horizontalVelocity = Vector3.zero;
        }
    }

    // ============================================================
    //  2d. SERANGAN PERISAI (SHIELD ATTACK)
    // ============================================================
    /// <summary>Mulai serangan perisai. Memakai kunci serangan yang sama dengan combo (tidak bisa tumpang tindih).</summary>
    public void PerformShieldAttack()
    {
        if (isDead || isAttacking) return;
        if (isDodging || isStunned || isParrying) return;

        // Stamina: serangan perisai lebih mahal daripada serangan combo.
        if (!SpendStamina(shieldAttackStaminaCost)) return;

        // Serangan perisai memutus rantai combo.
        comboIndex = -1;
        comboTimer = 0f;

        attackTimer = shieldAttackDuration;
        hitCountdown = shieldHitDelay;
        hitFired = false;
        isAttacking = true;
        isShieldAttack = true;

        if (animator != null)
        {
            // Sesuaikan kecepatan klip dengan durasi serangan.
            animator.SetFloat(ShieldAttackSpeedMultHash, shieldClipLength / shieldAttackDuration);
            animator.SetTrigger(ShieldAttackHash);
        }
    }

    private void FireShieldHit()
    {
        Vector3 position = shieldHitPoint != null
            ? shieldHitPoint.position
            : transform.position + transform.forward * shieldAttackRange;

        if (shieldHitEffectPrefab != null)
        {
            GameObject fx = Instantiate(shieldHitEffectPrefab, position, Quaternion.LookRotation(transform.forward));
            Destroy(fx, hitEffectLifetime);
        }

        // Tempat memanggil cek musuh di area, damage / stagger, dan suara benturan.
        onShieldAttackHit.Invoke();
    }

    // ============================================================
    //  2e. PARRY (BATTLE POSE)
    // ============================================================
    private void TryParry()
    {
        if (isDead || isParrying || isStunned || isDodging || isAttacking) return;
        if (parryCooldownTimer > 0f) return;
        if (!controller.isGrounded) return;

        isParrying = true;
        parryTimer = 0f;
        bufferTimer = 0f;   // buang antrean serangan lama

        if (animator != null)
        {
            animator.SetFloat(ParrySpeedMultHash, parryClipLength / parryDuration);
            animator.SetTrigger(ParryHash);
        }
    }

    private void TickParry(float dt)
    {
        parryTimer += dt;

        // Berdiri di tempat selama parry (direm cepat), arah hadap terkunci.
        horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, Vector3.zero, deceleration * dt);
        ApplyGravityAndMove(dt);

        if (parryTimer >= parryDuration)
        {
            isParrying = false;
            parryCooldownTimer = parryCooldown;
        }
    }

    // ============================================================
    //  3. GERAK + ROTASI + GRAVITASI
    // ============================================================
    /// <summary>Memakai stamina untuk satu aksi. True kalau boleh (atau kalau sistem stamina tidak dipakai).</summary>
    private bool SpendStamina(float cost)
    {
        if (stamina == null || cost <= 0f) return true;
        return stamina.TryConsume(cost);
    }

    /// <summary>
    /// Menentukan apakah pemain boleh berlari frame ini, sambil menguras stamina.
    /// Mulai berlari butuh stamina minimal (Min Stamina To Run); setelah mulai, berlari terus
    /// sampai stamina habis, lalu otomatis turun jadi berjalan.
    /// </summary>
    private bool UpdateRunStamina(float dt)
    {
        if (stamina == null) return isRunning;   // tanpa stamina: perilaku lama

        if (!isRunning)
        {
            runningWithStamina = false;
            return false;
        }

        // Saat menyerang kecepatan sudah dipelankan, jadi lari tidak menguras stamina.
        if (isAttacking) return true;

        if (!runningWithStamina)
        {
            if (stamina.IsExhausted || stamina.Current < minStaminaToRun) return false;
            runningWithStamina = true;
        }

        if (!stamina.Drain(runStaminaPerSecond, dt))
        {
            runningWithStamina = false;
            return false;
        }

        return true;
    }

    private void TickMovement(float dt)
    {
        // --- Arah relatif kamera (W selalu menjauh dari kamera) ---
        Vector3 forward = cameraTransform != null ? cameraTransform.forward : Vector3.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
        forward.Normalize();

        Vector3 right = cameraTransform != null ? cameraTransform.right : Vector3.right;
        right.y = 0f;
        if (right.sqrMagnitude < 0.0001f) right = Vector3.right;
        right.Normalize();

        Vector3 wishDirection = forward * moveInput.y + right * moveInput.x;

        // --- Kecepatan target ---
        float targetSpeed = 0f;
        if (moveInput.sqrMagnitude >= 0.01f)
        {
            // Berlari menguras stamina; kalau stamina habis, otomatis turun jadi berjalan.
            targetSpeed = UpdateRunStamina(dt) ? runSpeed : walkSpeed;

            // Pelan HANYA saat sedang menyerang (bukan setiap saat).
            if (isAttacking) targetSpeed *= attackMoveScale;
        }

        // Berhenti bergerak = berhenti berlari, jadi mulai berlari lagi harus melewati syarat stamina minimal.
        if (moveInput.sqrMagnitude < 0.01f) runningWithStamina = false;

        Vector3 targetVelocity = wishDirection * targetSpeed;

        // Accelerate / decelerate (bukan lerp) supaya tidak "slip".
        float rate = targetSpeed > horizontalVelocity.magnitude ? acceleration : deceleration;
        horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, targetVelocity, rate * dt);

        HandleRotation(dt);
        ApplyGravityAndMove(dt);
    }

    private void HandleRotation(float dt)
    {
        Vector3 faceDirection;

        if (faceCameraDirection)
            faceDirection = cameraTransform != null ? cameraTransform.forward : transform.forward;
        else
            faceDirection = horizontalVelocity;

        faceDirection.y = 0f;
        if (faceDirection.sqrMagnitude < 0.0001f) return;   // diam -> jangan putar

        Quaternion targetRotation = Quaternion.LookRotation(faceDirection.normalized, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRotation, turnSpeed * dt);
    }

    private void ApplyGravityAndMove(float dt)
    {
        isGrounded = controller.isGrounded;

        // Tekan ke bawah agar menempel lantai dan tidak memantul kecil.
        if (isGrounded && verticalVelocity < 0f)
            verticalVelocity = groundStickForce;

        verticalVelocity += gravity * dt;

        Vector3 motion = horizontalVelocity;
        motion.y = verticalVelocity;
        controller.Move(motion * dt);
    }

    // ============================================================
    //  4. KIRIM NILAI KE ANIMATOR
    // ============================================================
    private void PushToAnimator(float dt)
    {
        if (animator == null) return;

        // Saat dodge, Speed dikirim 0 supaya transisi idle/walk/run tidak ikut terpicu.
        float speed01 = (isDodging || isStunned || isParrying) ? 0f : GetNormalizedSpeed();
        animator.SetFloat(SpeedHash, speed01, speedDampTime, dt);
        animator.SetBool(GroundedHash, isGrounded && jumpGraceTimer <= 0f);

        // Arah gerak dalam ruang lokal karakter (untuk blend tree 8 arah).
        Vector3 localDirection = Vector3.zero;
        if (!isDodging && !isStunned && !isParrying && horizontalVelocity.sqrMagnitude > 0.01f)
            localDirection = transform.InverseTransformDirection(horizontalVelocity.normalized);

        animator.SetFloat(HorizontalHash, localDirection.x, speedDampTime, dt);
        animator.SetFloat(VerticalHash, localDirection.z, speedDampTime, dt);
    }

    /// <summary>
    /// Mengubah kecepatan nyata (m/s) menjadi nilai 0..1 untuk parameter Animator "Speed":
    ///   diam              -> 0.0
    ///   jalan (walkSpeed) -> 0.5
    ///   lari  (runSpeed)  -> 1.0
    /// Nilai di antaranya dihitung linear, jadi threshold Animator (0.1 / 0.55)
    /// tetap valid walaupun walkSpeed / runSpeed diubah di Inspector.
    /// </summary>
    private float GetNormalizedSpeed()
    {
        float speed = horizontalVelocity.magnitude;
        if (speed <= 0.001f) return 0f;

        if (speed <= walkSpeed)
            return 0.5f * (speed / Mathf.Max(walkSpeed, 0.01f));

        float runRange = Mathf.Max(runSpeed - walkSpeed, 0.01f);
        return Mathf.Clamp01(0.5f + 0.5f * (speed - walkSpeed) / runRange);
    }

    // ============================================================
    //  5. DEBUG ON-SCREEN
    // ============================================================
    private void OnGUI()
    {
        if (!showDebugInfo) return;

        bool animatorOk = animator != null && animator.runtimeAnimatorController != null;
        string animStatus = !animatorOk ? "SALAH (T-pose!)"
                          : animator.IsInTransition(0) ? "TRANSISI..."
                          : "OK";

        GUI.Box(new Rect(10, 10, 360, 245), "PlayerMovement Debug");
        GUI.Label(new Rect(20, 30, 340, 20), "Animator     : " + animStatus);
        GUI.Label(new Rect(20, 50, 340, 20), "Input        : " + (inputBlocked ? "DIBLOKIR (kursor bebas / pause)" : "aktif")
                                           + "  WASD=" + moveInput.ToString("F2"));
        GUI.Label(new Rect(20, 70, 340, 20),
            "Speed (m/s)  : " + horizontalVelocity.magnitude.ToString("F2")
            + "   walk=" + walkSpeed.ToString("F1") + " run=" + runSpeed.ToString("F1"));
        GUI.Label(new Rect(20, 90, 340, 20),
            "Speed (0..1) : " + GetNormalizedSpeed().ToString("F3") + "   [walk>0.1  run>0.55]");
        GUI.Label(new Rect(20, 110, 340, 20),
            "Grounded=" + isGrounded + "  Attack=" + isAttacking + "  Combo=" + comboIndex
            + "  HyperArmor=" + HasHyperarmor);
        GUI.Label(new Rect(20, 130, 340, 20), "isRunning=" + isRunning + "  Dead=" + isDead);
        GUI.Label(new Rect(20, 150, 340, 20), "RootMotion  : " + (animator != null && animator.applyRootMotion ? "AKTIF (bisa bentrok)" : "mati"));
        GUI.Label(new Rect(20, 170, 340, 20), "Dodge=" + isDodging + "  Kebal=" + IsInvincible + "  Cooldown=" + Mathf.Max(0f, dodgeCooldownTimer).ToString("F2"));
        GUI.Label(new Rect(20, 190, 340, 20), "Stagger=" + isStunned + "  KebalSetelahKena=" + Mathf.Max(0f, hitGraceTimer).ToString("F2"));
        GUI.Label(new Rect(20, 210, 340, 20), "Parry=" + isParrying + "  Jendela=" + IsParryWindowActive + "  Shield=" + isShieldAttack);
        GUI.Label(new Rect(20, 230, 340, 20),
            "StateTime=" + (animator != null ? animator.GetCurrentAnimatorStateInfo(0).normalizedTime.ToString("F2") : "-")
            + "  BukaDi=" + attackUnlockAt.ToString("F2") + "  KunciAnimasi=" + attackDrivenByAnimator);
    }

    // ============================================================
    //  6. API PUBLIK
    // ============================================================
    /// <summary>
    /// Panggil dari musuh / hitbox saat serangan mengenai pemain. Hasilnya memberi tahu pemanggil harus apa:
    ///   Hit        -> serangan kena: kurangi HP pemain.
    ///   Parried    -> pemain berhasil parry: JANGAN kurangi HP, buat PENYERANG stagger / terbuka untuk riposte.
    ///   Invincible -> pemain kebal (i-frame dodge / kebal setelah kena): tidak ada damage.
    ///   Dead       -> pemain sudah mati: abaikan.
    /// Pada hasil Hit tanpa Hyperarmor, karakter stagger, terdorong menjauh dari
    /// attackerPosition, dan menghadapnya.
    ///
    /// Pengecualian Hyperarmor: kalau HasHyperarmor true (serangan perisai atau tahap
    /// akhir combo), hasil tetap Hit supaya HP tetap berkurang, tetapi serangan tidak
    /// dibatalkan, animasi gethit tidak dimainkan, dan tidak ada stagger / knockback berarti.
    /// Kematian tetap normal: HP yang habis akan memicu PlayDeath() lewat Health.
    /// </summary>
    public HitResult TakeHit(Vector3 attackerPosition)
    {
        if (isDead) return HitResult.Dead;

        // Arah menjauh dari penyerang (bidang datar).
        Vector3 away = transform.position - attackerPosition;
        away.y = 0f;
        if (away.sqrMagnitude < 0.0001f) away = -transform.forward;
        away.Normalize();

        // 1) Parry berhasil kalau serangan tiba tepat di jendela parry.
        if (IsParryWindowActive)
        {
            if (faceAttackerOnHit)
                transform.rotation = Quaternion.LookRotation(-away, Vector3.up);

            // Persingkat sisa pemulihan supaya pemain bisa langsung membalas (riposte).
            parryTimer = Mathf.Max(parryTimer, parryDuration - parrySuccessRecovery);
            hitGraceTimer = Mathf.Max(hitGraceTimer, parrySuccessInvincibleTime);

            onParrySuccess.Invoke();
            return HitResult.Parried;
        }

        // 2) Kebal (i-frame dodge atau kebal setelah terkena serangan).
        if (IsInvincible) return HitResult.Invincible;

        // 3) Hyperarmor: serangan tertentu tidak bisa membatalkan serangan pemain.
        //    Yang terjadi cuma pengurangan HP (dilakukan pemanggil lewat Health),
        //    tanpa membatalkan serangan, tanpa animasi gethit, tanpa stagger, dan
        //    tanpa knockback berarti.
        //    Parry tetap didahulukan karena parry di atas sudah dicek lebih dulu.
        if (HasHyperarmor)
        {
            // Dorongan kecil supaya pukulan terasa fisik, tapi tidak sampai menggeser
            // posisi berarti. Satu kali geseran langsung (impuls), bukan kecepatan
            // per frame, dan sengaja tidak menyentuh horizontalVelocity yang sedang
            // dipakai gerak serangan supaya ayunan tidak terganggu.
            if (hyperarmorKnockback && hyperarmorKnockbackDistance > 0f && controller != null && controller.enabled)
                controller.Move(away * hyperarmorKnockbackDistance);

            // Event Hit tetap dipanggil supaya HP bar, suara, dan efek darah bereaksi.
            onHit.Invoke();

            // Penting: kembalikan Hit (bukan Invincible). Pemanggil hanya mengurangi HP
            // kalau hasil Hit, jadi kalau ini mengembalikan Invincible, HP tidak akan
            // berkurang sama sekali. Kematian tetap bisa terjadi lewat Health.TakeDamage.
            return HitResult.Hit;
        }

        // 4) Serangan kena (tanpa Hyperarmor): stagger + knockback seperti biasa.
        hitKnockbackDirection = away;

        // Hadap penyerang supaya animasi gethit terlihat wajar.
        if (faceAttackerOnHit)
            transform.rotation = Quaternion.LookRotation(-away, Vector3.up);

        // Batalkan semua aksi yang sedang berjalan.
        isAttacking = false;
        isShieldAttack = false;
        attackTimer = 0f;
        bufferTimer = 0f;
        comboIndex = -1;
        comboTimer = 0f;
        isDodging = false;
        dodgeCooldownTimer = dodgeCooldown;
        isParrying = false;
        parryCooldownTimer = parryCooldown;
        horizontalVelocity = Vector3.zero;

        isStunned = true;
        hitTimer = 0f;
        hitGraceTimer = hitInvincibleTime;

        if (animator != null)
        {
            animator.ResetTrigger(AttackHash);
            animator.ResetTrigger(ShieldAttackHash);
            animator.ResetTrigger(ParryHash);
            animator.ResetTrigger(JumpHash);
            animator.ResetTrigger(DodgeHash);

            // Sesuaikan kecepatan klip gethit dengan durasi stagger.
            animator.SetFloat(HitSpeedMultHash, hitClipLength / hitStunDuration);
            animator.SetTrigger(HitHash);
        }

        onHit.Invoke();
        return HitResult.Hit;
    }

    /// <summary>Versi tanpa posisi penyerang: dianggap datang dari depan karakter.</summary>
    public HitResult TakeHit()
    {
        return TakeHit(transform.position + transform.forward);
    }

    /// <summary>Panggil dari sistem HP / enemy / trigger untuk memainkan animasi death.</summary>
    public void PlayDeath()
    {
        if (isDead) return;

        isDead = true;
        isAttacking = false;
        isShieldAttack = false;
        isDodging = false;
        isStunned = false;
        isParrying = false;
        HasHyperarmor = false;   // Hyperarmor tidak berlaku kalau karakter sudah mati
        bufferTimer = 0f;
        horizontalVelocity = Vector3.zero;
        verticalVelocity = 0f;

        // CharacterController sengaja TIDAK dimatikan supaya gravitasi tetap bekerja
        // sampai animasi death selesai.
        if (animator != null)
        {
            animator.ResetTrigger(AttackHash);
            animator.ResetTrigger(JumpHash);
            animator.ResetTrigger(DodgeHash);
            animator.ResetTrigger(HitHash);
            animator.ResetTrigger(ShieldAttackHash);
            animator.ResetTrigger(ParryHash);
            animator.SetTrigger(DieHash);
        }

        onDeath.Invoke();
    }

    /// <summary>Menghidupkan kembali karakter di posisi tertentu (respawn / restart level).</summary>
    public void Respawn(Vector3 position)
    {
        isDead = false;
        isDodging = false;
        isStunned = false;
        isParrying = false;
        isShieldAttack = false;
        HasHyperarmor = false;
        hitGraceTimer = 0f;
        parryCooldownTimer = 0f;
        dodgeCooldownTimer = 0f;
        horizontalVelocity = Vector3.zero;
        verticalVelocity = 0f;
        comboIndex = -1;
        comboTimer = 0f;
        isAttacking = false;
        hitFired = true;
        attackTimer = 0f;
        bufferTimer = 0f;

        if (stamina != null) stamina.ResetStamina();
        runningWithStamina = false;

        // CharacterController harus dimatikan dulu saat teleport, kalau tidak
        // posisi bisa ditimpa kembali oleh controller pada Move() berikutnya.
        controller.enabled = false;
        transform.position = position;
        controller.enabled = true;

        if (animator != null)
        {
            animator.ResetTrigger(DieHash);
            animator.ResetTrigger(AttackHash);
            animator.ResetTrigger(JumpHash);
            animator.SetInteger(AttackIndexHash, 0);
            animator.ResetTrigger(DodgeHash);
            animator.ResetTrigger(HitHash);
            animator.ResetTrigger(ShieldAttackHash);
            animator.ResetTrigger(ParryHash);

            int idleHash = Animator.StringToHash(idleStateName);
            if (animator.HasState(0, idleHash))
                animator.Play(idleHash, 0, 0f);
            else
                Debug.LogWarning("[PlayerMovement] State '" + idleStateName + "' tidak ada di Animator layer 0. " +
                                 "Sesuaikan kolom 'Idle State Name' di Inspector.", this);
        }
    }

    // ============================================================
    //  GIZMO BANTUAN
    // ============================================================
    private void OnDrawGizmosSelected()
    {
        // Bola merah = titik hit serangan.
        Vector3 center = hitPoint != null ? hitPoint.position : transform.position + transform.forward * attackRange;
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(center, 0.12f);

        // Garis hijau = arah depan karakter.
        Gizmos.color = Color.green;
        Gizmos.DrawLine(transform.position, transform.position + transform.forward * 0.8f);
    }

    // ============================================================
    //  PROPERTY
    // ============================================================
    public bool IsDead => isDead;
    public bool IsAttacking => isAttacking;
    public bool IsDodging => isDodging;

    /// <summary>Stage combo yang sedang menyerang (0 = atack1, 1 = atack2, 2 = atack3). Dipakai saat event onAttackHit.</summary>
    public int CurrentComboIndex => comboIndex;

    /// <summary>True kalau serangan yang sedang berjalan adalah serangan perisai (bukan combo biasa).</summary>
    public bool IsCurrentAttackShield => isAttacking && isShieldAttack;

    /// <summary>True selama i-frame dodge atau kebal setelah terkena serangan. Cukup panggil TakeHit(); ia sudah mengecek ini.</summary>
    public bool IsInvincible =>
        (isDodging && dodgeTimer >= invincibleStart && dodgeTimer <= invincibleEnd) || hitGraceTimer > 0f;

    /// <summary>
    /// Titik acuan serangan saat ini: posisi hitPoint kalau diisi, kalau kosong
    /// memakai depan karakter + attackRange. Dipakai PlayerAttack untuk cek area musuh
    /// dan menggambar gizmo, supaya titik damage sama persis dengan titik efek.
    /// </summary>
    public Vector3 HitPointPosition => hitPoint != null
        ? hitPoint.position
        : transform.position + transform.forward * attackRange;

    /// <summary>
    /// True kalau serangan yang sedang berjalan punya Hyperarmor. Selama nilainya true,
    /// TakeHit() tidak akan membatalkan serangan, tidak memutar gethit, dan tidak
    /// memberi stagger: hanya HP yang berkurang.
    /// </summary>
    public bool HasHyperarmor { get; private set; }

    public bool IsStunned => isStunned;
    public bool IsShieldAttacking => isShieldAttack;
    public bool IsParrying => isParrying;

    /// <summary>True selama jendela parry aktif (serangan yang tiba sekarang akan di-parry).</summary>
    public bool IsParryWindowActive => isParrying && parryTimer >= parryWindowStart && parryTimer <= parryWindowEnd;
    public float CurrentSpeed => horizontalVelocity.magnitude;

    /// <summary>Nilai 0..1 yang dikirim ke parameter Animator "Speed".</summary>
    public float NormalizedSpeed => GetNormalizedSpeed();
    public Vector3 HorizontalVelocity => horizontalVelocity;
    public Vector2 MoveInput => moveInput;
}