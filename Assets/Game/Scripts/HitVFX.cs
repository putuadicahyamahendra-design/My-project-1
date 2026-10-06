using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// Efek darah / percikan saat karakter terkena serangan. Satu script ini
/// bisa dipakai oleh Player maupun Musuh karena bekerja lewat Health.Owner
/// dan dua event:
///   PlayerMovement.onHit()  -&gt; hubungkan ke SpawnHitVFX()
///   Health.onDamagedWithPosition / onDamaged -&gt; hubungkan ke SpawnHitVFX(...)
///
/// Arah sembur partikel dihitung dari posisi penyerang terakhir
/// (lastAttackerPosition). Kalau belum pernah di-set, penyerang dianggap
/// datang dari depan karakter.
///
/// Prefab sebaiknya berisi Particle System biasa. Durasi dihancurkan dihitung
/// dari durasi partikelnya (kalau Destroy When Particles End aktif), bukan
/// timer manual.
/// </summary>
[DisallowMultipleComponent]
public class HitVFX : MonoBehaviour
{
    // ============================================================
    //  PEMILIK
    // ============================================================
    [Header("Pemilik")]
    [Tooltip("Pakai Auto supaya terdeteksi dari komponen di GameObject ini (PlayerMovement / EnemyAI).")]
    [SerializeField] private HealthOwner overrideOwner = HealthOwner.Auto;

    // ============================================================
    //  VFX
    // ============================================================
    [Header("VFX Darah")]
    [Tooltip("Prefab partikel darah yang di-spawn saat terkena serangan.")]
    [SerializeField] private GameObject bloodPrefab = null;

    [Tooltip("Tinggi spawn dari kaki karakter (meter). 1.2 = kira-kira dada.")]
    [SerializeField, Range(0f, 3f)] private float spawnHeight = 1.2f;

    [Tooltip("Radius acak di sekitar titik spawn (meter) supaya tidak selalu muncul di titik yang sama.")]
    [SerializeField, Range(0f, 1f)] private float spawnRadius = 0.2f;

    [Tooltip("Kalau true, partikel menyembur menjauhi penyerang. Matikan kalau arah sudah diatur di prefab.")]
    [SerializeField] private bool sprayTowardAttacker = true;

    [Tooltip("Pengali ukuran efek.")]
    [SerializeField, Range(0.1f, 5f)] private float scaleMultiplier = 1f;

    [Tooltip("Pengali durasi efek sebelum dihancurkan (dipakai juga saat Destroy When Particles End aktif).")]
    [SerializeField, Range(0.1f, 5f)] private float lifetimeMultiplier = 1f;

    [Tooltip("Nilai damage di mana efek mencapai intensitas maksimal (mis. 30). Damage lebih kecil = lebih sedikit partikel.")]
    [SerializeField, Min(0.01f)] private float minDamageForMaxEffect = 30f;

    // ============================================================
    //  PARTIKEL
    // ============================================================
    [Header("Partikel")]
    [Tooltip("Kalau true, semua Particle System di prefab dipaksa Play() setelah di-instantiate.")]
    [SerializeField] private bool forcePlayOnSpawn = true;

    [Tooltip("Kalau true, efek dihancurkan tepat setelah partikel terakhir mati, bukan setelah Lifetime manual. " +
             "Kalau prefab tidak punya Particle System, atau partikelnya Looping, LifeTime manual (default) dipakai.")]
    [SerializeField] private bool destroyWhenParticlesEnd = true;

    [Tooltip("LifeTime manual efek kalau Destroy When Particles End tidak bisa dipakai (detik).")]
    [SerializeField, Range(0.2f, 5f)] private float fallbackLifetime = 1.5f;

    // ============================================================
    //  DEBUG
    // ============================================================
    [Header("Debug")]
    [Tooltip("Cetak pesan ke Console setiap efek di-spawn.")]
    [SerializeField] private bool logSpawn = false;

    // ============================================================
    //  STATE
    // ============================================================
    private HealthOwner resolvedOwner = HealthOwner.Player;
    private Vector3 lastAttackerPosition;
    private bool hasLastAttackerPosition;
    private float lastDamageAmount = -1f;   // -1 = belum pernah ada info damage

    // ============================================================
    //  UNITY LIFECYCLE
    // ============================================================
    private void Awake()
    {
        ResolveOwner();
    }

    private void ResolveOwner()
    {
        if (overrideOwner != HealthOwner.Auto)
        {
            resolvedOwner = overrideOwner;
            return;
        }

        if (GetComponent<PlayerMovement>() != null) resolvedOwner = HealthOwner.Player;
        else if (GetComponent<EnemyAI>() != null) resolvedOwner = HealthOwner.Enemy;
        else
        {
            resolvedOwner = HealthOwner.Player;
            Debug.LogWarning("[HitVFX] '" + name + "' tidak punya PlayerMovement maupun EnemyAI, " +
                             "jadi dianggap Player. Isi Override Owner di Inspector kalau salah.", this);
        }
    }

    // ============================================================
    //  API PUBLIK (bisa dipilih dari UnityEvent di Inspector)
    // ============================================================

    /// <summary>Versi tanpa parameter. Cocok untuk PlayerMovement.onHit -> SpawnHitVFX().</summary>
    public void SpawnHitVFX()
    {
        SpawnInternal(hasLastAttackerPosition ? lastAttackerPosition : Vector3.zero,
                      lastDamageAmount, hasAttacker: hasLastAttackerPosition);
    }

    /// <summary>Versi dengan posisi penyerang saja.</summary>
    public void SpawnHitVFX(Vector3 attackerPosition)
    {
        SetLastAttackerPosition(attackerPosition);
        SpawnInternal(attackerPosition, lastDamageAmount, hasAttacker: true);
    }

    /// <summary>Versi dengan damage saja. Posisi penyerang pakai yang tersimpan, atau depan karakter.</summary>
    public void SpawnHitVFXFromDamage(float damageAmount)
    {
        SetLastDamage(damageAmount);
        SpawnInternal(hasLastAttackerPosition ? lastAttackerPosition : Vector3.zero,
                      damageAmount, hasAttacker: hasLastAttackerPosition);
    }

    /// <summary>Versi lengkap: posisi penyerang + damage. Cocok untuk Health.onDamagedWithPosition.</summary>
    public void SpawnHitVFX(Vector3 attackerPosition, float damageAmount)
    {
        SetLastAttackerPosition(attackerPosition);
        SetLastDamage(damageAmount);
        SpawnInternal(attackerPosition, damageAmount, hasAttacker: true);
    }

    /// <summary>Set manual posisi penyerang untuk SpawnHitVFX() berikutnya.</summary>
    public void SetLastAttackerPosition(Vector3 attackerPosition)
    {
        lastAttackerPosition = attackerPosition;
        hasLastAttackerPosition = true;
    }

    private void SetLastDamage(float damageAmount)
    {
        if (damageAmount >= 0f) lastDamageAmount = damageAmount;
    }

    // ============================================================
    //  SPAWN
    // ============================================================
    private void SpawnInternal(Vector3 attackerPosition, float damageAmount, bool hasAttacker)
    {
        if (bloodPrefab == null) return;

        // Titik spawn di sekitar dada, acak sedikit supaya tidak selalu sama.
        Vector3 origin = transform.position + Vector3.up * spawnHeight;
        Vector3 spawnPos = origin + Random.insideUnitSphere * spawnRadius;

        // Arah sembur: menjauhi penyerang. Kalau penyerang tidak diketahui,
        // anggap dia ada di depan karakter, jadi darahnya menyembur ke belakang.
        Vector3 away;
        if (hasAttacker)
        {
            away = new Vector3(transform.position.x - attackerPosition.x, 0f,
                               transform.position.z - attackerPosition.z);
        }
        else
        {
            away = -transform.forward;
        }
        away.y = 0f;
        if (away.sqrMagnitude < 0.0001f) away = -transform.forward;
        away.Normalize();

        Quaternion rotation = sprayTowardAttacker ? Quaternion.LookRotation(away) : bloodPrefab.transform.rotation;

        GameObject effect = Instantiate(bloodPrefab, spawnPos, rotation);

        // Intensitas dari damage: damage besar -> skala lebih besar + lebih banyak partikel.
        float intensity = damageAmount > 0f && minDamageForMaxEffect > 0f
            ? Mathf.Clamp01(damageAmount / minDamageForMaxEffect)
            : 0.5f;
        effect.transform.localScale = bloodPrefab.transform.localScale * scaleMultiplier * Mathf.Lerp(0.6f, 1f, intensity);

        if (forcePlayOnSpawn) ForcePlay(effect);

        int extraBurst = Mathf.RoundToInt(Mathf.Lerp(2f, 20f, intensity));
        ParticleSystem[] systems = effect.GetComponentsInChildren<ParticleSystem>(true);
        for (int i = 0; i < systems.Length; i++)
            systems[i].Emit(extraBurst);

        float lifetime = fallbackLifetime * lifetimeMultiplier;
        if (destroyWhenParticlesEnd)
        {
            float particleDuration = GetEffectDuration(effect);
            if (particleDuration > 0f) lifetime = particleDuration * lifetimeMultiplier;
        }
        Destroy(effect, lifetime);

        if (logSpawn)
            Debug.Log("[HitVFX] Darah dimunculkan di " + spawnPos + " (intensity " + intensity.ToString("F2") +
                      ", owner '" + resolvedOwner + "').", this);
    }

    // ============================================================
    //  PARTIKEL (sama polanya dengan AttackVFX)
    // ============================================================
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

    public HealthOwner Owner => resolvedOwner;
}