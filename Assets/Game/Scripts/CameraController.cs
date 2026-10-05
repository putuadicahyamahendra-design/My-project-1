using UnityEngine;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Kamera third-person yang mengikuti karakter dan diputar dengan mouse.
///
/// Cara kerja: kamera mengorbit di sekeliling titik fokus (pivot) pada karakter.
///   - Sumbu X mouse  -> yaw   (memutar kamera ke kiri/kanan)
///   - Sumbu Y mouse  -> pitch (memutar kamera atas/bawah, dibatasi minPitch..maxPitch)
///
/// Setup paling simpel: pasang skrip ini di Main Camera, lalu isi kolom Target
/// dengan karakter. Tidak perlu membuat pivot tambahan di Hierarchy.
///
/// Input yang dipakai:
///   Gerak mouse  : memutar kamera (hanya aktif saat kursor terkunci)
///   Scroll wheel : zoom in / out
///   Escape       : buka kursor (pause / akses Editor)
/// </summary>
[DisallowMultipleComponent]
public class CameraController : MonoBehaviour
{
    /// <summary>Kecepatan halus untuk motion zoom (tidak bisa diubah dari Inspector).</summary>
    private const float ZoomSmoothRate = 12f;

    // ============================================================
    //  TARGET
    // ============================================================
    [Header("Target")]
    [Tooltip("Karakter yang diikuti. Kalau kosong akan dicari lewat tag 'Player'.")]
    [SerializeField] private Transform target;

    [Header("Pengaturan")]
    [Tooltip("Seberapa tinggi titik fokus di atas kaki karakter (meter). Roughly pinggang dada.")]
    [SerializeField, Range(0f, 3f)] private float heightOffset = 1.5f;

    [Tooltip("Geser kamera ke kanan (meter) untuk gaya over-the-shoulder. Isi 0 untuk kamera di belakang tengah.")]
    [SerializeField, Range(-1.5f, 1.5f)] private float shoulderOffset = 0.35f;

    // ============================================================
    //  ROTASI MOUSE
    // ============================================================
    [Header("Rotasi Mouse")]
    [Tooltip("Sensitivity. Mulai dari 3, naikkan kalau kurang cepat.")]
    [SerializeField, Range(0.1f, 20f)] private float mouseSensitivity = 3f;

    [Tooltip("Batas bawah look (angka negatif = kamera bisa naik, dilihat dari bawah karakter).")]
    [SerializeField, Range(-89f, 0f)] private float minPitch = -30f;

    [Tooltip("Batas atas look (angka positif = kamera menatap ke bawah).")]
    [SerializeField, Range(0f, 89f)] private float maxPitch = 70f;

    [Tooltip("Centang kalau gerakan mouse vertikal terasa terbalik.")]
    [SerializeField] private bool invertY = false;

    // ============================================================
    //  JARAK KAMERA
    // ============================================================
    [Header("Jarak Kamera")]
    [Tooltip("Jarak kamera maksimum dari karakter (meter). Nilai ini tidak berubah saat zoom; jarak aktif disimpan terpisah.")]
    [SerializeField, Range(0.5f, 15f)] private float distance = 3.5f;

    [Tooltip("Jarak terdekat kamera ke karakter (dipakai saat menabrak dinding).")]
    [SerializeField, Range(0.2f, 5f)] private float minDistance = 0.8f;

    [Tooltip("Kecepatan zoom memakai scroll wheel.")]
    [SerializeField, Range(0.5f, 20f)] private float zoomSpeed = 3f;

    [Header("Penghalus")]
    [Tooltip("Kecepatan kamera mengejar posisi target. Makin besar = makin kaku.")]
    [SerializeField, Range(1f, 40f)] private float positionDamping = 18f;

    [Tooltip("Kecepatan putar kamera. Makin besar = makin responsif, makin kecil = makin halus.")]
    [SerializeField, Range(5f, 60f)] private float rotationDamping = 30f;

    // ============================================================
    //  COLLISION
    // ============================================================
    [Header("Tabrakan Kamera")]
    [Tooltip("Centang supaya kamera tidak menembus dinding / obstacle.")]
    [SerializeField] private bool avoidObstacles = true;

    [Tooltip("Jari-jari bola yang dipakai untuk deteksi penghalang.")]
    [SerializeField, Range(0.05f, 1f)] private float collisionRadius = 0.25f;

    [Tooltip("Jeda tambahan dari dinding supaya kamera tidak menempel permukaan.")]
    [SerializeField, Range(0f, 0.5f)] private float collisionPadding = 0.15f;

    [Tooltip("Layer yang dianggap penghalang. Kosongkan (Nothing) = semua layer ikut dicek, kecuali karakter.")]
    [SerializeField] private LayerMask collisionMask = ~0;

    // ============================================================
    //  KURSOR
    // ============================================================
    [Header("Kursor")]
    [Tooltip("Kunci kursor mouse ke layar saat game dimulai.")]
    [SerializeField] private bool lockCursorOnStart = true;

    [Tooltip("Kalau true, kursor dikunci lagi setiap kali jendela game kembali fokus (alt-tab).")]
    [SerializeField] private bool relockOnFocus = true;

    [Tooltip("Kalau true, klik kiri saat kursor bebas (setelah menekan Escape) mengunci kursor lagi. " +
             "Matikan kalau memakai menu pause dengan tombol UI, supaya klik tombol tidak ikut mengunci kursor.")]
    [SerializeField] private bool relockOnClick = true;

    // ============================================================
    //  STATE
    // ============================================================
    private float yaw;          // rotasi horizontal (sumbu Y)
    private float pitch;        // rotasi vertikal  (sumbu X)
    private float targetDistance;
    private float currentDistance;   // jarak aktif (hasil zoom halus); 'distance' tetap menjadi batas maksimum
    private bool isCursorLocked;
    private readonly RaycastHit[] hitBuffer = new RaycastHit[16];   // buffer SphereCast, supaya tidak ada alokasi tiap frame

    // ============================================================
    //  UNITY LIFECYCLE
    // ============================================================
    private void Reset()
    {
        // Dipanggil saat komponen ditambahkan lewat Inspector.
        PlayerMovement movement = FindAnyObjectByType<PlayerMovement>();
        if (movement != null) target = movement.transform;

        targetDistance = distance;
        currentDistance = distance;
    }

    private void Awake()
    {
        if (target == null)
        {
            // 1) Cari lewat tag Player
            GameObject tagged = GameObject.FindGameObjectWithTag("Player");
            if (tagged != null) target = tagged.transform;
        }

        if (target == null)
        {
            // 2) Cari objek yang punya PlayerMovement
            PlayerMovement movement = FindAnyObjectByType<PlayerMovement>();
            if (movement != null) target = movement.transform;
        }

        targetDistance = distance;
        currentDistance = distance;
    }

    private void Start()
    {
        // Mulai dari belakang karakter, mengikuti arah hadap karakter.
        if (target != null)
        {
            yaw = target.eulerAngles.y;
            pitch = 12f;
        }

        SetCursorLocked(lockCursorOnStart);
    }

    private void OnEnable()
    {
        // Dipanggil juga setelah reassemble script / keluar dari Play Mode.
        if (lockCursorOnStart && Application.isPlaying)
            SetCursorLocked(true);
    }

    private void OnDisable()
    {
        if (!Application.isPlaying) return;
        SetCursorLocked(false);
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (!Application.isPlaying) return;
        if (hasFocus && relockOnFocus && lockCursorOnStart)
            SetCursorLocked(true);
    }

    private void LateUpdate()
    {
        if (target == null) return;

        float dt = Time.unscaledDeltaTime;   // kamera tetap jalan walau timeScale = 0

        ReadMouse();
        UpdateZoom(dt);
        ApplyRotationAndPosition(dt);
    }

    // ============================================================
    //  INPUT MOUSE
    // ============================================================
    private void ReadMouse()
    {
        bool escapePressed = false;
        Vector2 mouseDelta = Vector2.zero;

#if ENABLE_INPUT_SYSTEM
        Mouse mouse = Mouse.current;
        if (mouse != null)
        {
            // Hanya baca delta saat kursor terkunci, supaya tidak "teriak" saat klik editor.
            if (isCursorLocked) mouseDelta = mouse.delta.ReadValue();

            float scroll = mouse.scroll.ReadValue().y / 120f;
            if (isCursorLocked) ApplyZoomInput(scroll);

            // Setelah Escape, klik kiri mengunci kursor lagi.
            if (!isCursorLocked && relockOnClick && mouse.leftButton.wasPressedThisFrame)
                SetCursorLocked(true);
        }

        Keyboard keyboard = Keyboard.current;
        if (keyboard != null) escapePressed = keyboard.escapeKey.wasPressedThisFrame;

#elif ENABLE_LEGACY_INPUT_MANAGER
        if (isCursorLocked)
        {
            mouseDelta = new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y"));
            ApplyZoomInput(Input.GetAxis("Mouse ScrollWheel"));
        }
        else if (relockOnClick && Input.GetMouseButtonDown(0))
        {
            SetCursorLocked(true);
        }

        escapePressed = Input.GetKeyDown(KeyCode.Escape);
#else
        Debug.LogWarning("[CameraController] Tidak ada Input Handler aktif. Buka Edit > Project Settings > Player > Active Input Handling.");
#endif

        if (escapePressed && isCursorLocked)
            SetCursorLocked(false);

        if (!isCursorLocked || mouseDelta == Vector2.zero) return;

        // Skala delta mouse Input System = satuan piksel, jadi perlu dikali kecil.
        float scale = mouseSensitivity * 0.05f;

        yaw += mouseDelta.x * scale;
        pitch += (invertY ? 1f : -1f) * mouseDelta.y * scale;

        pitch = Mathf.Clamp(pitch, minPitch, maxPitch);

        // Cegah yaw melebar terus (keluar dari rentang float / halus di wrap).
        if (yaw > 360f) yaw -= 360f;
        else if (yaw < 0f) yaw += 360f;
    }

    private void ApplyZoomInput(float scroll)
    {
        if (Mathf.Approximately(scroll, 0f)) return;

        // Scroll naik = zoom in (jarak mengecil), scroll turun = zoom out.
        // Batas atas adalah 'distance' (maksimum) yang tidak ikut berubah saat zoom.
        targetDistance = Mathf.Clamp(targetDistance - scroll * zoomSpeed, minDistance, distance);
    }

    private void UpdateZoom(float dt)
    {
        // Zoom maju-mundur halus, tidak memotong minDistance secara mendadak.
        // Yang di-lerp adalah currentDistance, bukan distance (batas maksimum),
        // sehingga setelah zoom in kamu tetap bisa zoom out sampai jarak awal.
        targetDistance = Mathf.Clamp(targetDistance, minDistance, distance);
        currentDistance = Mathf.Lerp(currentDistance, targetDistance, 1f - Mathf.Exp(-ZoomSmoothRate * dt));
    }

    // ============================================================
    //  ROTASI + POSISI + COLLISION
    // ============================================================
    private void ApplyRotationAndPosition(float dt)
    {
        Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);

        // Haluskan rotasi supaya tidak kaku saat mouse digerakkan cepat.
        rotation = Quaternion.Slerp(transform.rotation, rotation, 1f - Mathf.Exp(-rotationDamping * dt));
        transform.rotation = rotation;

        // Titik fokus: sedikit di atas kaki karakter.
        Vector3 focus = target.position + Vector3.up * heightOffset;

        // Offset kamera dalam ruang rotasi tadi: ke belakang (-Z) dan geser shoulder.
        Vector3 offset = rotation * new Vector3(shoulderOffset, 0f, -Mathf.Max(currentDistance, 0.05f));
        float totalDistance = offset.magnitude;
        Vector3 direction = offset / totalDistance;

        float allowed = totalDistance;

        if (avoidObstacles)
        {
            // SphereCastNonAlloc (tanpa alokasi array tiap frame) + lewati karakter sendiri,
            // jadi tidak perlu atur layer terpisah.
            int hitCount = Physics.SphereCastNonAlloc(
                focus,
                collisionRadius,
                direction,
                hitBuffer,
                totalDistance + collisionPadding,
                collisionMask,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < hitCount; i++)
            {
                Transform hitTransform = hitBuffer[i].collider.transform;

                // Abaikan semua collider milik karakter yang diikuti.
                if (target.IsChildOf(hitTransform) || hitTransform.IsChildOf(target)) continue;

                allowed = Mathf.Min(allowed, hitBuffer[i].distance - collisionPadding);
            }
        }

        allowed = Mathf.Max(minDistance, allowed);
        Vector3 desiredPosition = focus + direction * allowed;

        Vector3 smoothed = Vector3.Lerp(
            transform.position,
            desiredPosition,
            1f - Mathf.Exp(-positionDamping * dt));

        // Kamera yang menabrak dinding harus ditarik masuk SEGERA. Kalau ikut diperhalus,
        // kamera sempat meluncur menembus dinding sebelum tertahan.
        Vector3 fromFocus = smoothed - focus;
        float smoothedDistance = fromFocus.magnitude;
        if (smoothedDistance > allowed && smoothedDistance > 0.0001f)
            smoothed = focus + fromFocus / smoothedDistance * allowed;

        transform.position = smoothed;
    }

    // ============================================================
    //  KURSOR
    // ============================================================
    /// <summary>Kunci / buka kursor mouse. Dipanggil juga dari tombol Pause / UI.</summary>
    public void SetCursorLocked(bool locked)
    {
        // Tidak ada early return: flag bisa tidak sinkron dengan kondisi kursor sebenarnya
        // (Unity membuka kursor sendiri saat Escape / alt-tab di Editor), jadi selalu terapkan ulang.
        isCursorLocked = locked;
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
    }

    public bool IsCursorLocked => isCursorLocked;

    // ============================================================
    //  PROPERTY
    // ============================================================
    public Transform Target
    {
        get => target;
        set => target = value;
    }

    public float Yaw
    {
        get => yaw;
        set => yaw = value;
    }

    public float Pitch
    {
        get => pitch;
        set => pitch = Mathf.Clamp(value, minPitch, maxPitch);
    }

    /// <summary>Arah pandang kamera di bidang datar. Dipakai PlayerMovement agar W selalu menjauh dari kamera.</summary>
    public void GetViewDirection(out Vector3 forward, out Vector3 right)
    {
        forward = transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
        forward.Normalize();

        right = transform.right;
        right.y = 0f;
        right.Normalize();
    }

    // ============================================================
    //  GIZMO
    // ============================================================
    private void OnDrawGizmos()
    {
        if (target == null) return;

        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(target.position + Vector3.up * heightOffset, collisionRadius);

        Gizmos.color = Color.yellow;
        Gizmos.DrawLine(target.position, target.position + transform.forward * (Application.isPlaying ? currentDistance : distance));
    }
}