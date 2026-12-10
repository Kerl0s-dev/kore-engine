namespace KoreEngine.UI;

public abstract class UIElement : Component
{
    public bool Visible = true;

    UICanvas? canvas;
    public UICanvas? Canvas   // remonte la hiérarchie si non assigné (éléments créés dans l'éditeur)
    {
        get
        {
            if (canvas != null) return canvas;
            for (var p = gameObject.transform.Parent; p != null; p = p.transform.Parent)
                if (p.GetComponent<UICanvas>() is { } c) return canvas = c;
            return null;
        }
        set => canvas = value;
    }

    public RectTransform RectTransform => (RectTransform)gameObject.transform;
    public RectF WorldRect => RectTransform.Rect;

    protected virtual Camera ResolveCamera() => Canvas?.ViewCamera ?? Camera.Main;

    Vector2 TopLeftScreen { get { var r = WorldRect; return ResolveCamera().WorldToScreen(new Vector2(r.Min.X, r.Max.Y)); } }
    public float ScreenX => TopLeftScreen.X;
    public float ScreenY => TopLeftScreen.Y;
    public float ScreenWidth => WorldRect.Width * Renderer.PixelsPerUnit * ResolveCamera().Zoom;
    public float ScreenHeight => WorldRect.Height * Renderer.PixelsPerUnit * ResolveCamera().Zoom;

    public override void Render(Renderer renderer, Camera? camera)
    {
        if (!Visible || UIContext.HideUI) return;
        Draw(renderer);
    }

    public abstract void Draw(Renderer renderer);
}

public class UIImage : UIElement
{
    public IntPtr Texture;
    public string TexturePath = "";
    public Color color = Color.White;

    public override void Draw(Renderer renderer)
    {
        if (Texture == IntPtr.Zero) return;

        float centerX = ScreenX + ScreenWidth / 2f;
        float centerY = ScreenY + ScreenHeight / 2f;

        renderer.DrawTexture(Texture, centerX, centerY, ScreenWidth, ScreenHeight, color);
    }

    public override IEnumerable<InspectorField> GetInspectorFields()
    {
        yield return new TextureField
        {
            Label = "Texture",
            Get = () => (Texture, TexturePath),
            Set = (tex, path) => { Texture = tex; TexturePath = path; }
        };

        yield return new ColorField
        {
            Label = "Color",
            Get = () => color,
            Set = v => color = v
        };
    }
}

public class UIText : UIElement
{
    public string Text = "Text";

    [AssetPath(".ttf", ".otf")]
    public string FontPath = "";

    public int Size = 24;

    public Color Color = new Color(255, 255, 255, 255);

    // Police résolue mémorisée : TextureCache.Resolve() touche le disque, on ne le refait
    // que si le chemin ou la taille changent (privé → ni sérialisé, ni affiché).
    IntPtr font;
    (string, int) fontKey;
    bool hasFont;

    public override void Draw(Renderer renderer)
    {
        if (string.IsNullOrEmpty(Text) || string.IsNullOrEmpty(FontPath)) return;

        IntPtr f = GetFont();
        var color = Color ?? new Color(255, 255, 255, 255);

        float centerX = ScreenX + ScreenWidth / 2f;
        float centerY = ScreenY + ScreenHeight / 2f;

        // Échelle uniforme avec le Canvas : le texte suit la résolution
        float scale = Canvas != null ? MathF.Min(Canvas.ScaleX, Canvas.ScaleY) : 1f;

        FontManager.DrawText(f, Text, centerX, centerY,
            (byte)color.R, (byte)color.G, (byte)color.B, (byte)color.A, scale);
    }

    IntPtr GetFont()
    {
        var key = (FontPath, Math.Max(1, Size));
        if (hasFont && key == fontKey) return font;

        fontKey = key;
        hasFont = true;
        font = FontManager.GetFont(TextureCache.Resolve(FontPath), key.Item2);
        return font;
    }
}
