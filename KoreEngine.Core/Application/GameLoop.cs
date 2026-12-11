using System.Text;
using SDL3;

namespace KoreEngine;

/// <summary>
/// Boucle de jeu minimale pour un jeu buildé — zéro dépendance à ImGui ou à
/// l'Editor. Pas de mode édition, pas de caméra éditeur : la scène utilise
/// toujours sa propre Camera, et le rendu se fait directement à l'écran
/// (pas de RenderTexture intermédiaire comme dans l'éditeur). C'est ce que
/// consomme le Program.cs généré par ProjectCreator pour un jeu exporté.
/// </summary>
public class GameLoop
{
    IntPtr window;
    public IntPtr WindowHandle => window;

    public Renderer Renderer;

    public bool Running { get; set; } = true;

    public static string Title { get; set; } = "";
    public int Width { get; private set; }
    public int Height { get; private set; }

    public GameLoop(string title, int width, int height)
    {
        // Fichier de log à côté de l'exécutable : le Player n'a pas de console
        FileLogger.Enable(Path.Combine(AppContext.BaseDirectory, "player.log"));

        Title = title;
        Width = width;
        Height = height;

        SDL.Init(SDL.InitFlags.Video);
        window = SDL.CreateWindow(title, width, height, SDL.WindowFlags.Resizable);
        SDL.StartTextInput(window);

        Renderer = new Renderer(window);
        ShaderCache.Init(Renderer);
        TextureCache.Init(Renderer);
        FontManager.Init(Renderer);
    }

    public void Run()
    {
        // Applique la scène en attente (la scène par défaut, si elle a été définie)
        // et crée la caméra de la scène si elle n'existe pas encore.
        // Cela permet de s'assurer que la scène et sa caméra sont prêtes avant
        // d'appeler Start() sur les composants de la scène.
        SceneManager.ApplyPendingScene();

        // Appelle Start() sur tous les composants de la scène, puis Start() sur
        // tous les composants de la caméra de la scène.
        // C'est le moment où les composants peuvent accéder à SceneManager.Current
        // et à sa caméra, et donc récupérer la taille de la fenêtre pour
        // initialiser correctement leur ViewWidth/ViewHeight.
        SceneManager.NotifyStart();

        while (Running)
        {
            // 1. Input
            Input.NewFrame();
            while (SDL.PollEvent(out var e))
            {
                switch (e.Type)
                {
                    case (uint)SDL.EventType.Quit:
                    case (uint)SDL.EventType.WindowCloseRequested:
                        Running = false;
                        break;
                }

                Input.HandleEvent(e);
            }

            // 2. Resize de la fenêtre réelle
            UpdateWindowSizeIfNeeded();

            // 3. Applique la scène en attente, puis logique de jeu
            SceneManager.ApplyPendingScene();
            UpdateViewportState();
            SceneManager.Update();

            if (SceneManager.Current == null && SceneManager.Current?.Camera == null)
            {
                throw new Exception("No scene or camera loaded. Please set a camera and a default scene.");
            }

            // 4. Rendu direct à l'écran, avec la caméra de la scène
            var camera = SceneManager.Current?.Camera;
            Renderer.PostProcess.Render(camera, () =>
            {
                Renderer.Clear(camera?.Color);
                SceneManager.RenderWorld(Renderer);
            });

            // L'UI est dessinée après les effets : elle n'est pas affectée par le post-processing
            SceneManager.RenderOverlay(Renderer);
            Renderer.Present();
        }
    }

    /// <summary>Resynchronise Width/Height sur la taille réelle de la fenêtre SDL,
    /// et répercute le nouveau format sur la caméra active de la scène.</summary>
    void UpdateWindowSizeIfNeeded()
    {
        SDL.GetWindowSize(window, out int w, out int h);
        if (w != Width || h != Height)
        {
            Width = w;
            Height = h;

            if (SceneManager.Current?.Camera is Camera cam)
            {
                cam.ViewWidth = w;
                cam.ViewHeight = h;
            }
        }
    }

    void UpdateViewportState()
    {
        SceneManager.ViewportWidth = Width;
        SceneManager.ViewportHeight = Height;

        SDL.GetMouseState(out float mx, out float my);
        SceneManager.ViewportMouseX = mx;
        SceneManager.ViewportMouseY = my;
        SceneManager.ViewportMouseInBounds = mx >= 0 && my >= 0 && mx < Width && my < Height;

        // Voir la note ci-dessous : la caméra doit suivre la taille réelle de la fenêtre
        if (SceneManager.Current?.Camera is Camera cam)
        {
            cam.ViewWidth = Width;
            cam.ViewHeight = Height;
        }
    }
}

/// <summary>
/// Réglages globaux du projet (scène de démarrage, état de la caméra éditeur, etc.)
/// </summary>
public static class ProjectSettings
{
    public static string? StartupScene { get; set; }

    static string FilePath => Path.Combine(SceneManager.AssetsDirectory, "ProjectSettings.txt");

    public static void Load()
    {
        StartupScene = null;

        if (!File.Exists(FilePath)) return;

        foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
        {
            string trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("#")) continue;

            int colon = trimmed.IndexOf(':');
            if (colon < 0) continue;

            string key = trimmed[..colon].Trim();
            string val = trimmed[(colon + 1)..].Trim();

            if (key == "StartupScene")
            {
                StartupScene = val;
            }
        }
    }

    public static void Save()
    {
        Directory.CreateDirectory(SceneManager.AssetsDirectory);

        var sb = new StringBuilder();
        sb.AppendLine("# KoreEngine Project Settings");
        sb.AppendLine($"StartupScene: {StartupScene ?? ""}");

        File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
    }
}

public class Time
{
    public static float deltaTime;
    static ulong lastTicks = 0; // Utiliser ulong pour correspondre à SDL.GetTicks()

    /// <summary>Delta time en secondes.</summary>
    public static void ComputeDeltaTime()
    {
        ulong now = SDL.GetTicks();

        // Conversion des millisecondes en secondes (/ 1000f) et correction de la soustraction
        float dt = (now - lastTicks) / 1000f;

        lastTicks = now;

        deltaTime = MathF.Max(dt, 0.0001f);
    }
}

public static class Input
{
    static readonly HashSet<KeyCode> held = new();                // maintenue enfoncée
    static readonly HashSet<KeyCode> pressedThisFrame = new();    // enfoncée cette frame
    static readonly HashSet<KeyCode> releasedThisFrame = new();   // relâchée cette frame

    /// À appeler UNE fois par frame, avant PollEvent.
    public static void NewFrame()
    {
        pressedThisFrame.Clear();
        releasedThisFrame.Clear();
    }

    public static void HandleEvent(SDL.Event e)
    {
        switch (e.Type)
        {
            case (uint)SDL.EventType.KeyDown:
                if (e.Key.Repeat) break;
                var down = (KeyCode)e.Key.Key;
                if (held.Add(down)) pressedThisFrame.Add(down);
                break;

            case (uint)SDL.EventType.KeyUp:
                var up = (KeyCode)e.Key.Key;
                if (held.Remove(up)) releasedThisFrame.Add(up);
                break;

            case (uint)SDL.EventType.WindowFocusLost:
                // Les KeyUp tombés pendant la perte de focus n'arrivent jamais : on évite les touches coincées.
                foreach (var k in held) releasedThisFrame.Add(k);
                held.Clear();
                break;
        }
    }

    public static bool GetKey(KeyCode key) => held.Contains(key);                    // maintenue
    public static bool GetKeyDown(KeyCode key) => pressedThisFrame.Contains(key);    // vient d'être enfoncée
    public static bool GetKeyUp(KeyCode key) => releasedThisFrame.Contains(key);     // vient d'être relâchée

    public static bool GetAnyKey() => held.Count > 0;
    public static bool GetAnyKeyDown() => pressedThisFrame.Count > 0;
}

public enum KeyCode
{
    A = (int)SDL.Keycode.A, B = (int)SDL.Keycode.B, C = (int)SDL.Keycode.C, D = (int)SDL.Keycode.D,
    E = (int)SDL.Keycode.E, F = (int)SDL.Keycode.F, G = (int)SDL.Keycode.G, H = (int)SDL.Keycode.H,
    I = (int)SDL.Keycode.I, J = (int)SDL.Keycode.J, K = (int)SDL.Keycode.K, L = (int)SDL.Keycode.L,
    M = (int)SDL.Keycode.M, N = (int)SDL.Keycode.N, O = (int)SDL.Keycode.O, P = (int)SDL.Keycode.P,
    Q = (int)SDL.Keycode.Q, R = (int)SDL.Keycode.R, S = (int)SDL.Keycode.S, T = (int)SDL.Keycode.T,
    U = (int)SDL.Keycode.U, V = (int)SDL.Keycode.V, W = (int)SDL.Keycode.W, X = (int)SDL.Keycode.X,
    Y = (int)SDL.Keycode.Y, Z = (int)SDL.Keycode.Z,

    Alpha0 = (int)SDL.Keycode.Alpha0, Alpha1 = (int)SDL.Keycode.Alpha1, Alpha2 = (int)SDL.Keycode.Alpha2,
    Alpha3 = (int)SDL.Keycode.Alpha3, Alpha4 = (int)SDL.Keycode.Alpha4, Alpha5 = (int)SDL.Keycode.Alpha5,
    Alpha6 = (int)SDL.Keycode.Alpha6, Alpha7 = (int)SDL.Keycode.Alpha7, Alpha8 = (int)SDL.Keycode.Alpha8,
    Alpha9 = (int)SDL.Keycode.Alpha9,

    Keypad0 = (int)SDL.Keycode.Kp0, Keypad1 = (int)SDL.Keycode.Kp1, Keypad2 = (int)SDL.Keycode.Kp2,
    Keypad3 = (int)SDL.Keycode.Kp3, Keypad4 = (int)SDL.Keycode.Kp4, Keypad5 = (int)SDL.Keycode.Kp5,
    Keypad6 = (int)SDL.Keycode.Kp6, Keypad7 = (int)SDL.Keycode.Kp7, Keypad8 = (int)SDL.Keycode.Kp8,
    Keypad9 = (int)SDL.Keycode.Kp9,
    KeypadPeriod = (int)SDL.Keycode.KpPeriod,
    KeypadDivide = (int)SDL.Keycode.KpDivide,
    KeypadMultiply = (int)SDL.Keycode.KpMultiply,
    KeypadMinus = (int)SDL.Keycode.KpMinus,
    KeypadPlus = (int)SDL.Keycode.KpPlus,
    KeypadEnter = (int)SDL.Keycode.KpEnter,

    F1 = (int)SDL.Keycode.F1, F2 = (int)SDL.Keycode.F2, F3 = (int)SDL.Keycode.F3, F4 = (int)SDL.Keycode.F4,
    F5 = (int)SDL.Keycode.F5, F6 = (int)SDL.Keycode.F6, F7 = (int)SDL.Keycode.F7, F8 = (int)SDL.Keycode.F8,
    F9 = (int)SDL.Keycode.F9, F10 = (int)SDL.Keycode.F10, F11 = (int)SDL.Keycode.F11, F12 = (int)SDL.Keycode.F12,
    F13 = (int)SDL.Keycode.F13, F14 = (int)SDL.Keycode.F14, F15 = (int)SDL.Keycode.F15, F16 = (int)SDL.Keycode.F16,
    F17 = (int)SDL.Keycode.F17, F18 = (int)SDL.Keycode.F18, F19 = (int)SDL.Keycode.F19, F20 = (int)SDL.Keycode.F20,
    F21 = (int)SDL.Keycode.F21, F22 = (int)SDL.Keycode.F22, F23 = (int)SDL.Keycode.F23, F24 = (int)SDL.Keycode.F24,

    Escape = (int)SDL.Keycode.Escape,
    Space = (int)SDL.Keycode.Space,
    LeftShift = (int)SDL.Keycode.LShift,
    RightShift = (int)SDL.Keycode.RShift,
    LeftControl = (int)SDL.Keycode.LCtrl,
    RightControl = (int)SDL.Keycode.RCtrl,
    LeftAlt = (int)SDL.Keycode.LAlt,
    RightAlt = (int)SDL.Keycode.RAlt,
    LeftArrow = (int)SDL.Keycode.Left,
    RightArrow = (int)SDL.Keycode.Right,
    UpArrow = (int)SDL.Keycode.Up,
    DownArrow = (int)SDL.Keycode.Down,
    Tab = (int)SDL.Keycode.Tab,
    Enter = (int)SDL.Keycode.Return,
    Backspace = (int)SDL.Keycode.Backspace,
    LeftBracket = (int)SDL.Keycode.LeftBracket,
    RightBracket = (int)SDL.Keycode.RightBracket,
    Comma = (int)SDL.Keycode.Comma,
    Period = (int)SDL.Keycode.Period,
    Minus = (int)SDL.Keycode.Minus,
    Plus = (int)SDL.Keycode.Plus,
    Equals = (int)SDL.Keycode.Equals,
    Semicolon = (int)SDL.Keycode.Semicolon,
    Quote = (int)SDL.Keycode.Apostrophe,      // corrigé : DblApostrophe est le caractère "
    BackQuote = (int)SDL.Keycode.Grave,
    Slash = (int)SDL.Keycode.Slash,
    Backslash = (int)SDL.Keycode.Backslash,
    CapsLock = (int)SDL.Keycode.Capslock,
    NumLock = (int)SDL.Keycode.NumLockClear,
    PrintScreen = (int)SDL.Keycode.PrintScreen,
    ScrollLock = (int)SDL.Keycode.ScrollLock,
    Pause = (int)SDL.Keycode.Pause,
    Insert = (int)SDL.Keycode.Insert,
    Delete = (int)SDL.Keycode.Delete,
    Home = (int)SDL.Keycode.Home,
    End = (int)SDL.Keycode.End,
    PageUp = (int)SDL.Keycode.Pageup,
    PageDown = (int)SDL.Keycode.Pagedown,
}
