using UnityEngine;
using UnityEngine.Events;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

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
    }

    private void Awake()
    {
        controller = GetComponent<CharacterController>();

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
            "Jump", "Attack", "AttackIndex", "Die", "Dodge", "DodgeSpeedMult"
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
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        jumpGraceTimer -= dt;      // hitung mundur masa tunggu setelah lompat
        dodgeCooldownTimer -= dt;  // hitung mundur jeda antar dodge

        if (isDead)
        {
            // Karakter mati: tidak ada input, hanya melambat dan tetap terkena gravitasi.
            horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, Vector3.zero, deceleration * dt);
            ApplyGravityAndMove(dt);
            PushToAnimator(dt);
            return;
        }

        ReadInput();
        TickAttack(dt);

        if (isDodging) TickDodge(dt);   // saat dodge, gerak biasa dikunci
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
            }

            Mouse mouse = Mouse.current;
            if (mouse != null)
                attackPressed = mouse.leftButton.wasPressedThisFrame;

#elif ENABLE_LEGACY_INPUT_MANAGER
            // --- Input Manager lama ---
            moveInput     = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
            isRunning     = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            jumpPressed   = Input.GetButtonDown("Jump");
            dodgePressed  = Input.GetKeyDown(KeyCode.LeftControl);
            attackPressed = Input.GetMouseButtonDown(0);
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

        // ---- Buffer input serang ----
        bufferTimer = Mathf.Max(0f, bufferTimer - Time.deltaTime);
        if (attackPressed) bufferTimer = inputBufferTime;
    }

    private void TryJump()
    {
        if (!controller.isGrounded) return;
        if (isAttacking) return;
        if (isDodging) return;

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
                FireHit();
            }
        }

        if (attackTimer <= 0f) isAttacking = false;

        // Kalau combo sudah lama tidak dipakai, mulai dari atack1 lagi.
        if (comboTimer <= 0f && !isAttacking)
            comboIndex = -1;

        // Ada input serang tersimpan di buffer -> jalankan.
        if (!isAttacking && bufferTimer > 0f)
        {
            bufferTimer = 0f;
            PerformAttack();
        }
    }

    /// <summary>Mulai satu serangan. Bisa dipanggil dari UI / Animation Event juga.</summary>
    public void PerformAttack()
    {
        if (isDead) return;
        if (isAttacking) return;      // serangan tidak boleh menimpa dirinya sendiri
        if (isDodging) return;        // tidak bisa menyerang saat dodge (input tetap masuk buffer)
        if (comboLength <= 0) return; // serangan dimatikan

        comboIndex = (comboIndex + 1) % comboLength;
        comboTimer = comboResetTime;
        attackTimer = attackDuration;
        hitCountdown = hitDelay;
        hitFired = false;
        isAttacking = true;

        if (animator != null)
        {
            // Index dulu, baru trigger, supaya Animator memilih atack1 / atack2 / atack3 yang benar.
            animator.SetInteger(AttackIndexHash, comboIndex);
            animator.SetTrigger(AttackHash);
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

    // ============================================================
    //  2b. SIDE STEP (DODGE)
    // ============================================================
    private void TryDodge()
    {
        if (isDead || isDodging) return;
        if (dodgeCooldownTimer > 0f) return;
        if (!controller.isGrounded) return;

        if (isAttacking)
        {
            if (!dodgeCancelsAttack) return;

            // Batalkan serangan yang sedang berjalan.
            isAttacking = false;
            attackTimer = 0f;
            bufferTimer = 0f;
            if (animator != null) animator.ResetTrigger(AttackHash);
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
    //  3. GERAK + ROTASI + GRAVITASI
    // ============================================================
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
            targetSpeed = isRunning ? runSpeed : walkSpeed;

            // Pelan HANYA saat sedang menyerang (bukan setiap saat).
            if (isAttacking) targetSpeed *= attackMoveScale;
        }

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
        float speed01 = isDodging ? 0f : GetNormalizedSpeed();
        animator.SetFloat(SpeedHash, speed01, speedDampTime, dt);
        animator.SetBool(GroundedHash, isGrounded && jumpGraceTimer <= 0f);

        // Arah gerak dalam ruang lokal karakter (untuk blend tree 8 arah).
        Vector3 localDirection = Vector3.zero;
        if (!isDodging && horizontalVelocity.sqrMagnitude > 0.01f)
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

        GUI.Box(new Rect(10, 10, 360, 185), "PlayerMovement Debug");
        GUI.Label(new Rect(20, 30, 340, 20), "Animator     : " + animStatus);
        GUI.Label(new Rect(20, 50, 340, 20), "Input        : " + (inputBlocked ? "DIBLOKIR (kursor bebas / pause)" : "aktif")
                                           + "  WASD=" + moveInput.ToString("F2"));
        GUI.Label(new Rect(20, 70, 340, 20),
            "Speed (m/s)  : " + horizontalVelocity.magnitude.ToString("F2")
            + "   walk=" + walkSpeed.ToString("F1") + " run=" + runSpeed.ToString("F1"));
        GUI.Label(new Rect(20, 90, 340, 20),
            "Speed (0..1) : " + GetNormalizedSpeed().ToString("F3") + "   [walk>0.1  run>0.55]");
        GUI.Label(new Rect(20, 110, 340, 20),
            "Grounded=" + isGrounded + "  Attack=" + isAttacking + "  Combo=" + comboIndex);
        GUI.Label(new Rect(20, 130, 340, 20), "isRunning=" + isRunning + "  Dead=" + isDead);
        GUI.Label(new Rect(20, 150, 340, 20), "RootMotion  : " + (animator != null && animator.applyRootMotion ? "AKTIF (bisa bentrok)" : "mati"));
        GUI.Label(new Rect(20, 170, 340, 20), "Dodge=" + isDodging + "  Kebal=" + IsInvincible + "  Cooldown=" + Mathf.Max(0f, dodgeCooldownTimer).ToString("F2"));
    }

    // ============================================================
    //  6. API PUBLIK
    // ============================================================
    /// <summary>Panggil dari sistem HP / enemy / trigger untuk memainkan animasi death.</summary>
    public void PlayDeath()
    {
        if (isDead) return;

        isDead = true;
        isAttacking = false;
        isDodging = false;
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
            animator.SetTrigger(DieHash);
        }

        onDeath.Invoke();
    }

    /// <summary>Menghidupkan kembali karakter di posisi tertentu (respawn / restart level).</summary>
    public void Respawn(Vector3 position)
    {
        isDead = false;
        isDodging = false;
        dodgeCooldownTimer = 0f;
        horizontalVelocity = Vector3.zero;
        verticalVelocity = 0f;
        comboIndex = -1;
        comboTimer = 0f;
        isAttacking = false;
        hitFired = true;
        attackTimer = 0f;
        bufferTimer = 0f;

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

    /// <summary>True selama jendela i-frame dodge. Sistem damage musuh harus mengecek ini sebelum melukai pemain.</summary>
    public bool IsInvincible => isDodging && dodgeTimer >= invincibleStart && dodgeTimer <= invincibleEnd;
    public float CurrentSpeed => horizontalVelocity.magnitude;

    /// <summary>Nilai 0..1 yang dikirim ke parameter Animator "Speed".</summary>
    public float NormalizedSpeed => GetNormalizedSpeed();
    public Vector3 HorizontalVelocity => horizontalVelocity;
    public Vector2 MoveInput => moveInput;
}