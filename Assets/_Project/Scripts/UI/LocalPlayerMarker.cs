using UnityEngine;

/// <summary>
/// 自分のキャラクターの頭上に出す△マーク（ビュー）。RunnerMember の子として生成するため、
/// 先頭交代で並びが変わっても自分のキャラクターに追従する。自分以外のキャラクターには付けない。
/// 見た目は仮のもの（最終デザインは対象外）。
/// </summary>
public class LocalPlayerMarker : MonoBehaviour
{
    private const int TextureSize = 64;

    private static Sprite s_triangleSprite;

    [Tooltip("キャラクターの足元からマークの中心までの高さ（m）")]
    [SerializeField, Min(0f)] private float _height = 2.2f;
    [Tooltip("マークの大きさ（m）")]
    [SerializeField, Min(0.05f)] private float _size = 0.5f;
    [Tooltip("マークの色")]
    [SerializeField] private Color _color = Color.white;
    [Tooltip("上下にゆれる幅（m）。0でゆれない")]
    [SerializeField, Min(0f)] private float _bobAmplitude = 0.08f;

    private Transform _icon;

    /// <summary>指定したプレイヤーの子に△マークを付ける。すでに付いていればそれを返す。</summary>
    public static LocalPlayerMarker Attach(RunnerMember member)
    {
        if (member == null)
        {
            return null;
        }

        LocalPlayerMarker existing = member.GetComponentInChildren<LocalPlayerMarker>(true);
        if (existing != null)
        {
            return existing;
        }

        var marker = new GameObject("LocalPlayerMarker");
        marker.transform.SetParent(member.transform, false);
        return marker.AddComponent<LocalPlayerMarker>();
    }

    private void Awake()
    {
        var icon = new GameObject("Triangle");
        icon.transform.SetParent(transform, false);
        _icon = icon.transform;

        SpriteRenderer sr = icon.AddComponent<SpriteRenderer>();
        sr.sprite = GetTriangleSprite();
        sr.color = _color;
        sr.sortingOrder = 100;
        // スプライトの元サイズ(1m)を指定の大きさにそろえる。
        _icon.localScale = Vector3.one * _size;
        UpdatePose();
    }

    private void LateUpdate()
    {
        UpdatePose();
    }

    private void UpdatePose()
    {
        // 親の回転・拡大に影響されず、頭上に置いてカメラの向きにそろえる。
        float bob = _bobAmplitude > 0f ? Mathf.Sin(Time.time * 4f) * _bobAmplitude : 0f;
        transform.position = transform.parent.position + Vector3.up * (_height + bob);

        Camera cam = Camera.main;
        if (cam != null)
        {
            transform.rotation = cam.transform.rotation;
        }
    }

    // 下向きの△を実行時に1枚だけ生成して使い回す（外部アセット・シェーダー不要）。
    private static Sprite GetTriangleSprite()
    {
        if (s_triangleSprite != null)
        {
            return s_triangleSprite;
        }

        var texture = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, false)
        {
            name = "LocalPlayerMarker_Triangle",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };

        var pixels = new Color32[TextureSize * TextureSize];
        float last = TextureSize - 1f;
        for (int y = 0; y < TextureSize; y++)
        {
            // 上ほど広い（下向きの△）。y=最上段で全幅、最下段で幅0。
            float half = (y / last) * 0.5f;
            for (int x = 0; x < TextureSize; x++)
            {
                float u = x / last - 0.5f;
                pixels[y * TextureSize + x] = Mathf.Abs(u) <= half
                    ? new Color32(255, 255, 255, 255)
                    : new Color32(255, 255, 255, 0);
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply(false, true);

        // 1m四方になるよう pixelsPerUnit をテクスチャ幅に合わせる。
        s_triangleSprite = Sprite.Create(texture, new Rect(0, 0, TextureSize, TextureSize),
            new Vector2(0.5f, 0.5f), TextureSize);
        return s_triangleSprite;
    }
}
