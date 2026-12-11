using SDL3;

namespace KoreEngine.UI;

public readonly struct RectF
{
    public readonly Vector2 Min, Max;   // monde, Y-haut : Min = coin bas-gauche
    public RectF(Vector2 min, Vector2 max) { Min = min; Max = max; }
    public float Width => Max.X - Min.X;
    public float Height => Max.Y - Min.Y;
}

public class RectTransform : Transform
{
    public Vector2 AnchorMin = new(0.5f, 0.5f);
    public Vector2 AnchorMax = new(0.5f, 0.5f);
    public Vector2 Pivot = new(0.5f, 0.5f);
    public Vector2 SizeDelta = new(1f, 1f);
    // Position (héritée) = AnchoredPosition : pivot relatif au point d'ancrage, en MÈTRES (unités monde).
    // SizeDelta est en PIXELS (convertis via Renderer.PixelsPerUnit dans Rect). Taille minimale : 1 px.
    static float MinSizeWorld => 1f / Renderer.PixelsPerUnit;

    RectF ParentRect
    {
        get
        {
            if (Parent?.transform is RectTransform pr) return pr.Rect;
            var p = Parent != null ? Parent.transform.WorldPosition : new Vector2(0f, 0f);
            return new RectF(p, p);   // parent non-rect : zone de taille nulle
        }
    }

    Vector2 AnchorReference(RectF p) => new(
        p.Min.X + p.Width * (AnchorMin.X + (AnchorMax.X - AnchorMin.X) * Pivot.X),
        p.Min.Y + p.Height * (AnchorMin.Y + (AnchorMax.Y - AnchorMin.Y) * Pivot.Y));

    public RectF Rect
    {
        get
        {
            var p = ParentRect;
            var r = AnchorReference(p);

            // Si SizeDelta est en pixels, convertissez-le en unités monde :
            float sizeFactor = 1f / Renderer.PixelsPerUnit;

            float w = p.Width * (AnchorMax.X - AnchorMin.X) + (SizeDelta.X * sizeFactor);
            float h = p.Height * (AnchorMax.Y - AnchorMin.Y) + (SizeDelta.Y * sizeFactor);

            float minX = r.X + Position.X - Pivot.X * w;
            float minY = r.Y + Position.Y - Pivot.Y * h;
            return new RectF(new Vector2(minX, minY), new Vector2(minX + w, minY + h));
        }
    }

    // Position monde du pivot : c'est ce que lisent les gizmos.
    public override Vector2 WorldPosition
    {
        get { var r = Rect; return new Vector2(r.Min.X + Pivot.X * r.Width, r.Min.Y + Pivot.Y * r.Height); }
    }

    protected override Vector2 ComputeLocalPosition(Vector2 worldPos, Transform parentTransform, Vector2 safeParentScale)
    {
        var r = AnchorReference(ParentRect);
        return new Vector2(worldPos.X - r.X, worldPos.Y - r.Y);
    }

    public void SetWorldRect(Vector2 min, Vector2 max)
    {
        var p = ParentRect;
        var r = AnchorReference(p);
        float w = MathF.Max(MinSizeWorld, max.X - min.X);
        float h = MathF.Max(MinSizeWorld, max.Y - min.Y);
        SizeDelta = new Vector2((w - p.Width * (AnchorMax.X - AnchorMin.X)) * Renderer.PixelsPerUnit,
                                (h - p.Height * (AnchorMax.Y - AnchorMin.Y)) * Renderer.PixelsPerUnit);
        Position = new Vector2(min.X - r.X + Pivot.X * w, min.Y - r.Y + Pivot.Y * h);
    }

    public override IEnumerable<InspectorField> GetInspectorFields()
    {
        yield return new FloatField { Label = "Pos X", Get = () => Position.X * Renderer.PixelsPerUnit, Set = v => Position = new Vector2(v / Renderer.PixelsPerUnit, Position.Y) };
        yield return new FloatField { Label = "Pos Y", Get = () => Position.Y * Renderer.PixelsPerUnit, Set = v => Position = new Vector2(Position.X, v / Renderer.PixelsPerUnit) };
        yield return new FloatField { Label = "Width", Get = () => SizeDelta.X, Set = v => SizeDelta = new Vector2(v, SizeDelta.Y) };
        yield return new FloatField { Label = "Height", Get = () => SizeDelta.Y, Set = v => SizeDelta = new Vector2(SizeDelta.X, v) };
        yield return new FloatField { Label = "Anchor Min X", Get = () => AnchorMin.X, Set = v => AnchorMin = new Vector2(v, AnchorMin.Y) };
        yield return new FloatField { Label = "Anchor Min Y", Get = () => AnchorMin.Y, Set = v => AnchorMin = new Vector2(AnchorMin.X, v) };
        yield return new FloatField { Label = "Anchor Max X", Get = () => AnchorMax.X, Set = v => AnchorMax = new Vector2(v, AnchorMax.Y) };
        yield return new FloatField { Label = "Anchor Max Y", Get = () => AnchorMax.Y, Set = v => AnchorMax = new Vector2(AnchorMax.X, v) };
        yield return new FloatField { Label = "Pivot X", Get = () => Pivot.X, Set = v => Pivot = new Vector2(v, Pivot.Y) };
        yield return new FloatField { Label = "Pivot Y", Get = () => Pivot.Y, Set = v => Pivot = new Vector2(Pivot.X, v) };
    }
}

public class UICanvas : UIElement
{
    public float ReferenceWidth = 1920f;
    public float ReferenceHeight = 1080f;

    readonly Camera overlayCamera = new();

    public void SyncSize() => RectTransform.SizeDelta = new Vector2(ReferenceWidth, ReferenceHeight);

    /// Vue Scene : la caméra éditeur. Vue Game : caméra virtuelle qui cadre le canvas (match hauteur).
    public Camera ViewCamera
    {
        get
        {
            SyncSize();
            if (UIContext.WorldCamera != null) return UIContext.WorldCamera;

            var r = RectTransform.Rect;
            overlayCamera.ViewWidth = SceneManager.ViewportWidth;
            overlayCamera.ViewHeight = SceneManager.ViewportHeight;
            overlayCamera.Zoom = ReferenceHeight > 0 ? SceneManager.ViewportHeight / ReferenceHeight : 1f;
            overlayCamera.Position = new Vector2((r.Min.X + r.Max.X) * 0.5f, (r.Min.Y + r.Max.Y) * 0.5f);
            return overlayCamera;
        }
    }

    // Compat : UIText & co utilisent peut-être encore ScaleX/ScaleY
    public float ScaleX => ViewCamera.Zoom;
    public float ScaleY => ViewCamera.Zoom;

    protected override Camera ResolveCamera() => ViewCamera;

    public T Add<T>(T element) where T : UIElement
    {
        if (gameObject?.Scene == null)
            throw new InvalidOperationException("UICanvas.Add() : appelle scene.Add(canvasObject) avant canvas.Add(...).");

        var go = GameObject.CreateUI(element.GetType().Name);
        gameObject.Scene.Add(go);
        go.transform.AttachToParentKeepLocal(gameObject, gameObject.Scene); // garde la position locale : centré dans le canvas
        element.Canvas = this;
        go.AddComponent(element);
        return element;
    }

    public override void Draw(Renderer renderer) => SyncSize();

    public override IEnumerable<InspectorField> GetInspectorFields()
    {
        yield return new IntField
        {
            Label = "Reference Width",
            Get = () => (int)ReferenceWidth,
            Set = v => ReferenceWidth = v,
            Min = 1,
            Max = 7680
        };

        yield return new IntField
        {
            Label = "Reference Height",
            Get = () => (int)ReferenceHeight,
            Set = v => ReferenceHeight = v,
            Min = 1,
            Max = 4320
        };
    }
}

public static class UIContext
{
    /// Non-null pendant le rendu du panel UI Editor : le canvas est vu à travers cette caméra.
    public static Camera? WorldCamera;

    /// True pendant le rendu de la vue Scene : l'UI n'y apparaît pas.
    public static bool HideUI;

    public static UICanvas? FindCanvas(GameObject? obj)
    {
        for (var o = obj; o != null; o = o.transform.Parent)
            if (o.GetComponent<UICanvas>() is { } c) return c;
        return null;
    }

    /// Rend uniquement le canvas et ses enfants.
    public static void RenderCanvas(UICanvas canvas, Renderer renderer, Camera camera)
    {
        var prev = WorldCamera;
        WorldCamera = camera;
        try { canvas.gameObject.Render(renderer, camera); }
        finally { WorldCamera = prev; }
    }
}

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

public enum ButtonType
{
    Color,
    Image
}

public class UIButton : UIElement
{
    public ButtonType ButtonType = ButtonType.Image;

    public IntPtr TextureNormal;
    public IntPtr TextureHover;
    public IntPtr TexturePressed;

    public string TextureNormalPath = "";
    public string TextureHoverPath = "";
    public string TexturePressedPath = "";

    public Color NormalColor = new Color(255, 255, 255, 255);
    public Color HoverColor = new Color(200, 200, 200, 255);
    public Color PressedColor = new Color(150, 150, 150, 255);

    public KoreEvent OnClick = new();

    bool hovered, pressed;

    // ---------------------------------------------------------------
    // Update
    // ---------------------------------------------------------------

    public override void Update()
    {
        float mx = SceneManager.ViewportMouseX;
        float my = SceneManager.ViewportMouseY;
        bool overViewport = SceneManager.ViewportMouseInBounds;

        hovered = overViewport &&
                  mx >= ScreenX && mx <= ScreenX + ScreenWidth &&
                  my >= ScreenY && my <= ScreenY + ScreenHeight;

        if (hovered)
        {
            bool mouseDown = (SDL.GetMouseState(out _, out _) & SDL.MouseButtonFlags.Left) != 0;
            if (mouseDown && !pressed) { pressed = true; OnClick.Invoke(); }
            else if (!mouseDown) pressed = false;
        }
        else pressed = false;
    }

    // ---------------------------------------------------------------
    // Draw
    // ---------------------------------------------------------------

    public override void Draw(Renderer renderer)
    {
        IntPtr tex = hovered ? (pressed ? TexturePressed : TextureHover) : TextureNormal;
        if (tex == IntPtr.Zero) tex = TextureNormal;

        float centerX = ScreenX + ScreenWidth / 2f;
        float centerY = ScreenY + ScreenHeight / 2f;

        if (ButtonType == ButtonType.Color)
        {
            Color color = hovered ? (pressed ? PressedColor : HoverColor) : NormalColor;
            renderer.DrawTexture(tex, centerX, centerY, ScreenWidth, ScreenHeight, color);
        }
        else if (ButtonType == ButtonType.Image)
        {
            if (tex != IntPtr.Zero)
                renderer.DrawTexture(tex, centerX, centerY, ScreenWidth, ScreenHeight, Color.White);
        }
    }

    public override IEnumerable<InspectorField> GetInspectorFields()
    {
        yield return new EnumField
        {
            Label = "Button Type",
            Names = Enum.GetNames<ButtonType>(),
            Get = () => (int)ButtonType,
            Set = v => { ButtonType = (ButtonType)v; }
        };

        if (ButtonType == ButtonType.Image)
        {
            yield return new TextureField
            {
                Label = "Normal Texture",
                Get = () => (TextureNormal, TextureNormalPath),
                Set = (tex, path) => { TextureNormal = tex; TextureNormalPath = path; }
            };
            yield return new TextureField
            {
                Label = "Hover Texture",
                Get = () => (TextureHover, TextureHoverPath),
                Set = (tex, path) => { TextureHover = tex; TextureHoverPath = path; }
            };
            yield return new TextureField
            {
                Label = "Pressed Texture",
                Get = () => (TexturePressed, TexturePressedPath),
                Set = (tex, path) => { TexturePressed = tex; TexturePressedPath = path; }
            };
        }
        else if (ButtonType == ButtonType.Color)
        {
            yield return new TextureField
            {
                Label = "Normal Texture",
                Get = () => (TextureNormal, TextureNormalPath),
                Set = (tex, path) => { TextureNormal = tex; TextureNormalPath = path; }
            };
            yield return new ColorField
            {
                Label = "Normal Color",
                Get = () => NormalColor,
                Set = v => NormalColor = v
            };
            yield return new ColorField
            {
                Label = "Hover Color",
                Get = () => HoverColor,
                Set = v => HoverColor = v
            };
            yield return new ColorField
            {
                Label = "Pressed Color",
                Get = () => PressedColor,
                Set = v => PressedColor = v
            };
        }

        yield return new KoreEventField
        {
            Label = "On Click",
            Get = () => OnClick
        };
    }
}
