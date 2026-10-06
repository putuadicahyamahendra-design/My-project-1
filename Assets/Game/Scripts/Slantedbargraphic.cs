using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Elemen UI berbentuk bar dengan ujung kanan miring (seperti jajargenjang), dipakai oleh
/// PlayerHealthBar untuk meniru gaya bar HP game Souls-like.
///
/// Cara kerja: tinggi dan lebar bar mengikuti RectTransform-nya. Properti FillAmount (0..1)
/// menentukan seberapa panjang bar terisi dari kiri. Ujung kanan selalu miring dengan sudut
/// yang sama (Slant, dalam piksel), jadi bentuk bar tetap konsisten di semua tingkat HP.
///
/// Script ini adalah komponen UI biasa: bisa dipasang manual di objek UI, tapi biasanya
/// dibuat otomatis oleh PlayerHealthBar. File ini harus tetap bernama SlantedBarGraphic.cs
/// (sama dengan nama class) supaya Unity bisa menambahkannya lewat kode.
/// </summary>
[RequireComponent(typeof(CanvasRenderer))]
public class SlantedBarGraphic : MaskableGraphic
{
    [Tooltip("Seberapa penuh bar (0 = kosong, 1 = penuh), terisi dari kiri.")]
    [SerializeField, Range(0f, 1f)] private float fillAmount = 1f;

    [Tooltip("Kemiringan ujung kanan (piksel). Sisi atas bar lebih jauh ke kanan sebesar nilai ini. 0 = ujung tegak lurus.")]
    [SerializeField, Min(0f)] private float slant = 12f;

    /// <summary>Seberapa penuh bar, 0..1. Mengubah nilai ini langsung menggambar ulang bar.</summary>
    public float FillAmount
    {
        get => fillAmount;
        set
        {
            value = Mathf.Clamp01(value);
            if (Mathf.Approximately(fillAmount, value)) return;

            fillAmount = value;
            SetVerticesDirty();
        }
    }

    /// <summary>Kemiringan ujung kanan dalam piksel.</summary>
    public float Slant
    {
        get => slant;
        set
        {
            value = Mathf.Max(0f, value);
            if (Mathf.Approximately(slant, value)) return;

            slant = value;
            SetVerticesDirty();
        }
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();

        // Bar kosong tidak menggambar apa-apa.
        if (fillAmount <= 0.0001f) return;

        Rect rect = GetPixelAdjustedRect();
        float s = Mathf.Min(slant, rect.width);

        // Sisi bawah bar terisi sepanjang (lebar - kemiringan) x fillAmount, lalu sisi atas
        // digeser ke kanan sebesar kemiringan, tapi tidak boleh melewati tepi kanan.
        float bottomRight = rect.xMin + (rect.width - s) * fillAmount;
        float topRight = Mathf.Min(bottomRight + s, rect.xMax);

        UIVertex vertex = UIVertex.simpleVert;
        vertex.color = color;

        vertex.position = new Vector3(rect.xMin, rect.yMin);   // 0: kiri bawah
        vh.AddVert(vertex);
        vertex.position = new Vector3(rect.xMin, rect.yMax);   // 1: kiri atas
        vh.AddVert(vertex);
        vertex.position = new Vector3(topRight, rect.yMax);    // 2: kanan atas
        vh.AddVert(vertex);
        vertex.position = new Vector3(bottomRight, rect.yMin); // 3: kanan bawah
        vh.AddVert(vertex);

        vh.AddTriangle(0, 1, 2);
        vh.AddTriangle(2, 3, 0);
    }
}