using UnityEngine;

/// <summary>
/// Efek visual serangan pemain: efek slash saat mengayun dan percikan saat mengenai musuh.
/// Pasang di GameObject Player (yang sama dengan PlayerMovement dan PlayerAttack).
///
/// Tidak perlu menyambung event apa pun di Inspector. Script ini membaca dua event
/// dari PlayerAttack:
///   Swung     -&gt; dipanggil di momen pukulan (kena atau meleset)  -&gt; memunculkan SLASH
///   EnemyHit  -&gt; dipanggil tiap musuh yang terkena damage         -&gt; memunculkan IMPACT (percikan)
///
/// Slash muncul di depan pemain dengan posisi dan rotasi yang bisa diatur per tahap combo
/// (atack1, atack2, atack3), jadi tiap ayunan bisa memakai arah sayatan berbeda.
/// Impact muncul tepat di badan musuh yang kena, menghadap ke arah pemain.
///
/// Prefab efek yang dipakai bisa dari asset mana pun (partikel atau mesh). Semua efek
/// dihapus otomatis setelah lifetime-nya habis.
/// </summary>
[RequireComponent(typeof(PlayerAttack))]
[RequireComponent(typeof(PlayerMovement))]
[DisallowMultipleComponent]
public class AttackVFX : MonoBehaviour
{
    // ============================================================
    //  SLASH
    // ============================================================
    [Header("Slash (efek ayunan)")]
    [Tooltip("Prefab slash untuk tiap tahap combo: elemen 0 = atack1, elemen 1 = atack2, elemen 2 = atack3. " +
             "Kalau tahap combo lebih banyak dari daftar ini, daftar diulang dari awal. Boleh diisi satu prefab yang sama.")]
    [SerializeField] private GameObject[] comboSlashPrefabs = new GameObject[0];

    [Tooltip("Prefab slash khusus serangan perisai (klik kanan). Kosongkan kalau tidak ingin ada efek slash.")]
    [SerializeField] private GameObject shieldSlashPrefab = null;

    [Tooltip("Posisi slash relatif terhadap badan pemain (X = kanan, Y = atas, Z = depan), dalam meter.")]
    [SerializeField] private Vector3 slashLocalOffset = new Vector3(0f, 1.1f, 0.9f);

    [Tooltip("Rotasi tambahan (derajat Euler) untuk tiap tahap combo, supaya sayatannya berbeda arah. " +
             "Elemen 0 = atack1, 1 = atack2, 2 = atack3. Nilai awal: miring ke satu sisi, sisi lawan, lalu tegak.")]
    [SerializeField]
    private Vector3[] comboSlashRotation = new Vector3[]
    {
        new Vector3(0f, 0f, 0f),
        new Vector3(0f, 0f, 180f),
        new Vector3(0f, 0f, 90f)
    };

    [Tooltip("Rotasi tambahan (derajat Euler) untuk efek slash serangan perisai.")]
    [SerializeField] private Vector3 shieldSlashRotation = Vector3.zero;

    [Tooltip("Pengali ukuran efek slash. Naikkan kalau efek terlalu kecil untuk karakter.")]
    [SerializeField, Range(0.1f, 5f)] private float slashScale = 1f;

    [Tooltip("Kalau true, efek slash menempel pada pemain dan ikut bergerak bersamanya.")]
    [SerializeField] private bool slashFollowsPlayer = true;

    [Tooltip("Lama efek slash hidup sebelum dihapus (detik). Samakan dengan durasi animasi efeknya.")]
    [SerializeField, Range(0.2f, 5f)] private float slashLifetime = 1.5f;

    // ============================================================
    //  IMPACT
    // ============================================================
    [Header("Impact (percikan saat kena musuh)")]
    [Tooltip("Prefab percikan / hit spark yang muncul di badan musuh saat kena combo biasa.")]
    [SerializeField] private GameObject impactPrefab = null;

    [Tooltip("Prefab percikan khusus serangan perisai. Kosongkan untuk memakai Impact Prefab yang sama.")]
    [SerializeField] private GameObject shieldImpactPrefab = null;

    [Tooltip("Pengali ukuran efek percikan.")]
    [SerializeField, Range(0.1f, 5f)] private float impactScale = 1f;

    [Tooltip("Lama efek percikan hidup sebelum dihapus (detik).")]
    [SerializeField, Range(0.2f, 5f)] private float impactLifetime = 1.5f;

    [Tooltip("Kalau true, percikan menyembur ke arah pemain (berlawanan arah pukulan), seperti benturan sungguhan. " +
             "Matikan kalau efek percikannya sudah punya arah sendiri.")]
    [SerializeField] private bool sprayTowardPlayer = true;

    // ============================================================
    //  PARTIKEL
    // ============================================================
    [Header("Partikel")]
    [Tooltip("Kalau true, semua Particle System di prefab efek langsung dipaksa Play() setelah di-instantiate. " +
             "Aktifkan kalau 'Play On Awake' tidak bekerja (mis. sistem tidak otomatis nyala, atau prefab hasil duplikasi aktif-nya aneh).")]
    [SerializeField] private bool forcePlayOnSpawn = true;

    [Tooltip("Kalau true, efek dihancurkan saat durasi partikelnya selesai, bukan setelah Slash Lifetime / Impact Lifetime. " +
             "Kalau prefab tidak punya Particle System, atau partikelnya Looping, nilai Lifetime di atas dipakai.")]
    [SerializeField] private bool destroyWhenParticlesEnd = true;

    // ============================================================
    //  DEBUG
    // ============================================================
    [Header("Debug")]
    [Tooltip("Cetak pesan ke Console tiap efek dimunculkan. Matikan setelah selesai debugging.")]
    [SerializeField] private bool logSpawn = false;

    // ============================================================
    //  STATE
    // ============================================================
    private PlayerAttack playerAttack;
    private PlayerMovement playerMovement;

    // ============================================================
    //  UNITY LIFECYCLE
    // ============================================================
    private void Awake()
    {
        playerAttack = GetComponent<PlayerAttack>();
        playerMovement = GetComponent<PlayerMovement>();
    }

    private void OnEnable()
    {
        if (playerAttack == null) playerAttack = GetComponent<PlayerAttack>();

        playerAttack.Swung += OnSwung;
        playerAttack.EnemyHit += OnEnemyHit;
    }

    private void OnDisable()
    {
        // Wajib dilepas, kalau tidak event masih memanggil script yang sudah nonaktif.
        if (playerAttack == null) return;

        playerAttack.Swung -= OnSwung;
        playerAttack.EnemyHit -= OnEnemyHit;
    }

    // ============================================================
    //  SLASH
    // ============================================================
    private void OnSwung(bool isShield)
    {
        GameObject prefab;
        Vector3 extraRotation;

        if (isShield)
        {
            prefab = shieldSlashPrefab;
            extraRotation = shieldSlashRotation;
        }
        else
        {
            int index = Mathf.Max(0, playerMovement.CurrentComboIndex);

            prefab = PickFromArray(comboSlashPrefabs, index);
            extraRotation = comboSlashRotation != null && comboSlashRotation.Length > 0
                ? comboSlashRotation[index % comboSlashRotation.Length]
                : Vector3.zero;
        }

        if (prefab == null) return;

        // Posisi dan rotasi dihitung dari badan pemain, jadi slash selalu muncul di depan arah hadap.
        Vector3 position = transform.TransformPoint(slashLocalOffset);
        Quaternion rotation = transform.rotation * Quaternion.Euler(extraRotation);

        GameObject effect = Instantiate(prefab, position, rotation);
        effect.transform.localScale = prefab.transform.localScale * slashScale;

        if (slashFollowsPlayer)
            effect.transform.SetParent(transform, true);

        if (forcePlayOnSpawn) ForcePlay(effect);

        float lifetime = slashLifetime;
        if (destroyWhenParticlesEnd)
        {
            float particleDuration = GetEffectDuration(effect);
            if (particleDuration > 0f) lifetime = particleDuration;
        }
        Destroy(effect, lifetime);

        if (logSpawn)
            Debug.Log("[AttackVFX] Slash '" + prefab.name + "' dimunculkan" + (isShield ? " (perisai)" : "") + ".", this);
    }

    // ============================================================
    //  IMPACT
    // ============================================================
    private void OnEnemyHit(Vector3 point, Vector3 attackDirection, bool isShield)
    {
        GameObject prefab = isShield && shieldImpactPrefab != null ? shieldImpactPrefab : impactPrefab;
        if (prefab == null) return;

        // Percikan menyembur ke arah pemain (berlawanan arah pukulan) kalau diminta.
        Vector3 facing = sprayTowardPlayer ? -attackDirection : attackDirection;
        Quaternion rotation = facing.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(facing) : Quaternion.identity;

        GameObject effect = Instantiate(prefab, point, rotation);
        effect.transform.localScale = prefab.transform.localScale * impactScale;

        if (forcePlayOnSpawn) ForcePlay(effect);

        float lifetime = impactLifetime;
        if (destroyWhenParticlesEnd)
        {
            float particleDuration = GetEffectDuration(effect);
            if (particleDuration > 0f) lifetime = particleDuration;
        }
        Destroy(effect, lifetime);

        if (logSpawn)
            Debug.Log("[AttackVFX] Impact '" + prefab.name + "' dimunculkan di " + point + ".", this);
    }

    // ============================================================
    //  PARTIKEL
    // ============================================================
    /// <summary>Memaksa semua Particle System di objek efek (termasuk anak) untuk langsung Play.</summary>
    private void ForcePlay(GameObject effect)
    {
        ParticleSystem[] systems = effect.GetComponentsInChildren<ParticleSystem>(true);
        for (int i = 0; i < systems.Length; i++)
            systems[i].Play(true);
    }

    /// <summary>Durasi total partikel (delay + duration + umur partikel), atau -1 kalau tidak ada / looping.</summary>
    private float GetEffectDuration(GameObject effect)
    {
        ParticleSystem[] systems = effect.GetComponentsInChildren<ParticleSystem>(true);
        if (systems == null || systems.Length == 0) return -1f;

        float max = -1f;
        foreach (ParticleSystem ps in systems)
        {
            // Salah satu sistem looping tidak berhenti sendiri. Kalau dilewati begitu saja, efek bisa
            // dihancurkan oleh durasi sistem lain yang lebih pendek. Kembalikan -1 supaya Lifetime manual dipakai.
            if (ps.main.loop) return -1f;

            float total = ResolveMax(ps.main.startDelay) + ps.main.duration + ResolveMax(ps.main.startLifetime);
            if (total > max) max = total;
        }
        return max;
    }

    private static float ResolveMax(ParticleSystem.MinMaxCurve value)
    {
        switch (value.mode)
        {
            case ParticleSystemCurveMode.Constant: return value.constant;
            case ParticleSystemCurveMode.TwoConstants: return value.constantMax;
            default: return value.curveMultiplier; // perkiraan untuk mode kurva
        }
    }

    // ============================================================
    //  UTILITAS
    // ============================================================
    /// <summary>Mengambil elemen dari array dengan indeks yang diulang dari awal bila melebihi panjangnya.</summary>
    private static GameObject PickFromArray(GameObject[] array, int index)
    {
        if (array == null || array.Length == 0) return null;
        return array[index % array.Length];
    }
}