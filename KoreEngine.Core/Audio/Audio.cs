using SDL3;

namespace KoreEngine;

public static class AudioManager
{
    static IntPtr mixer;
    static bool initialized = false;

    // Volume par défaut de chaque clip chargé via LoadAudioAsset (réglage d'import .kmeta)
    static readonly Dictionary<IntPtr, float> clipVolume = new();
    // Volume demandé par la source (SetTrackVolume) et clip actuellement lié à chaque track
    static readonly Dictionary<IntPtr, float> trackUserGain = new();
    static readonly Dictionary<IntPtr, IntPtr> trackAudio = new();
    // Tracks réutilisés pour les sons ponctuels dont le volume n'est pas standard
    static readonly List<IntPtr> oneShotTracks = new();

    public static void Init()
    {
        if (initialized) return;
        Mixer.Init();
        mixer = Mixer.CreateMixerDevice(SDL.AudioDeviceDefaultPlayback, IntPtr.Zero);
        initialized = true;
    }

    // Charge un fichier audio (chemin déjà résolu, sans réglages d'import)
    public static IntPtr LoadAudio(string path, bool predecode = false)
    {
        return Mixer.LoadAudio(mixer, path, predecode);
    }

    /// <summary>
    /// Charge un clip du projet en appliquant ses réglages d'import (.kmeta) :
    /// mode de chargement (mémoire ou flux) et volume par défaut.
    /// </summary>
    public static IntPtr LoadAudioAsset(string path)
    {
        var settings = AudioImportSettings.Load(path);
        IntPtr audio = LoadAudio(TextureCache.Resolve(path), predecode: settings.LoadMode == AudioLoadMode.InMemory);
        if (audio != IntPtr.Zero) clipVolume[audio] = settings.Volume;
        return audio;
    }

    // Crée un track réutilisable
    public static IntPtr CreateTrack()
    {
        return Mixer.CreateTrack(mixer);
    }

    static void ApplyTrackGain(IntPtr track)
    {
        float user = trackUserGain.TryGetValue(track, out var g) ? g : 1f;
        float clip = trackAudio.TryGetValue(track, out var a) && clipVolume.TryGetValue(a, out var v) ? v : 1f;
        Mixer.SetTrackGain(track, user * clip);
    }

    // Joue un son fire-and-forget (effets sonores)
    public static void PlaySound(IntPtr audio)
    {
        // Volume standard : lecture directe, comme avant.
        if (!clipVolume.TryGetValue(audio, out var volume) || volume >= 0.999f)
        {
            Mixer.PlayAudio(mixer, audio);
            return;
        }

        // Volume réglé : il faut un track pour porter le gain. On réutilise un track libre.
        IntPtr track = IntPtr.Zero;
        foreach (var t in oneShotTracks)
            if (!Mixer.TrackPlaying(t)) { track = t; break; }

        if (track == IntPtr.Zero)
        {
            track = Mixer.CreateTrack(mixer);
            oneShotTracks.Add(track);
        }

        Mixer.SetTrackAudio(track, audio);
        Mixer.SetTrackGain(track, volume);
        Mixer.PlayTrack(track, 0);
    }

    // Joue un track avec options
    public static void PlayTrack(IntPtr track, IntPtr audio, bool loop = false)
    {
        Mixer.SetTrackAudio(track, audio);
        trackAudio[track] = audio;
        ApplyTrackGain(track);            // volume de la source x volume du clip

        uint props = SDL.CreateProperties();
        if (loop) SDL.SetNumberProperty(props, Mixer.Props.PlayLoopsNumber, -1);
        Mixer.PlayTrack(track, props);
        SDL.DestroyProperties(props);
    }

    public static void PauseTrack(IntPtr track) => Mixer.PauseTrack(track);
    public static void ResumeTrack(IntPtr track) => Mixer.ResumeTrack(track);
    public static void StopTrack(IntPtr track) => Mixer.StopTrack(track, 10);
    public static bool StopAllTracks(long fadeOutSeconds = 0) => Mixer.StopAllTracks(mixer, fadeOutSeconds);

    public static void SetTrackVolume(IntPtr track, float gain)
    {
        trackUserGain[track] = gain;
        ApplyTrackGain(track);
    }

    public static void SetMasterVolume(float gain) => Mixer.SetMixerGain(mixer, gain);

    public static void DestroyAudio(IntPtr audio)
    {
        clipVolume.Remove(audio);
        Mixer.DestroyAudio(audio);
    }

    public static void DestroyTrack(IntPtr track)
    {
        trackUserGain.Remove(track);
        trackAudio.Remove(track);
        Mixer.DestroyTrack(track);
    }

    public static void SetTrackPitch(IntPtr track, float ratio) => Mixer.SetTrackFrequencyRatio(track, ratio);

    // position en unités du monde du jeu, relative au listener (voir note plus bas)
    public static unsafe void SetTrackPosition(IntPtr track, float x, float y, float z = 0f)
    {
        var pos = new Mixer.Point3D { X = x, Y = y, Z = z };
        Mixer.Point3D* ptr = &pos;
        Mixer.SetTrack3DPosition(track, (nint)ptr);
    }

    // désactive la spatialisation (repasse le track en mixage standard stéréo)
    public static void ClearTrackPosition(IntPtr track) => Mixer.SetTrack3DPosition(track, IntPtr.Zero);

    public static void Quit()
    {
        if (!initialized) return;

        clipVolume.Clear();
        trackUserGain.Clear();
        trackAudio.Clear();
        oneShotTracks.Clear();

        Mixer.DestroyMixer(mixer);
        Mixer.Quit();
        initialized = false;
    }
}

public class AudioSource : Component
{
    public string ClipPath = "";
    public float Volume = 1f;
    public float Pitch = 1f;
    public bool Loop = false;
    public bool Spatial2D = false;
    public bool PlayOnStart = false;

    [NonSerialized] IntPtr audio = IntPtr.Zero;
    [NonSerialized] IntPtr track = IntPtr.Zero;
    [NonSerialized] string loadedPath = "";
    [NonSerialized] DateTime loadedMetaStamp;

    public override IEnumerable<InspectorField> GetInspectorFields()
    {
        yield return new AudioClipField
        {
            Label = "Clip",
            Get = () => ClipPath,
            Set = v => ClipPath = v
        };

        yield return new FloatField
        {
            Label = "Volume",
            Get = () => Volume,
            // Applique aussi le changement à un son déjà en cours de lecture.
            Set = v => { Volume = v; if (track != IntPtr.Zero) AudioManager.SetTrackVolume(track, v); },
            Value = 0.01f,
            Min = 0f,
            Max = 1f
        };

        yield return new FloatField
        {
            Label = "Pitch",
            Get = () => Pitch,
            Set = v => Pitch = v,
            Value = 0.01f,
            Min = 0.1f,
            Max = 3f
        };

        yield return new BoolField
        {
            Label = "Loop",
            Get = () => Loop,
            Set = v => Loop = v
        };

        yield return new BoolField
        {
            Label = "Spatial 2D",
            Get = () => Spatial2D,
            Set = v => Spatial2D = v
        };

        yield return new BoolField
        {
            Label = "Play On Start",
            Get = () => PlayOnStart,
            Set = v => PlayOnStart = v
        };

        yield return new TextField
        {
            Label = "Status",
            Get = () => track != IntPtr.Zero ? "Playing" : "Stopped"
        };

        yield return new ButtonField
        {
            Label = "Play",
            Action = Play,
            Tooltip = "Prévisualiser le clip (fonctionne aussi en mode édition)."
        };

        yield return new ButtonField
        {
            Label = "Stop",
            Action = Stop
        };
    }

    public override void Start()
    {
        if (PlayOnStart) Play();
    }

    public override void Update()
    {
        if (Spatial2D && track != IntPtr.Zero && gameObject != null)
        {
            var worldPos = gameObject.transform.WorldPosition;

            // Récupère la position de la caméra (adapte selon l'API de ton moteur)
            var cameraPos = Camera.Main != null ? Camera.Main.transform.WorldPosition : default; // ou Vector2.Zero

            // Calcule la position relative par rapport à l'écran/caméra
            float relX = worldPos.X - cameraPos.X;
            float relY = worldPos.Y - cameraPos.Y;

            AudioManager.SetTrackPosition(track, relX, relY);
        }
    }

    public void Play()
    {
        // Même résolution que les textures : marche dans l'éditeur ET dans le jeu buildé
        // (le chemin sérialisé peut être absolu, ou relatif au projet comme "Assets/clip.wav").
        string resolved = string.IsNullOrEmpty(ClipPath) ? "" : TextureCache.Resolve(ClipPath);

        if (resolved.Length == 0 || !File.Exists(resolved))
        {
            Logger.Warning($"[AudioSourceComponent] Fichier audio introuvable : {ClipPath}");
            return;
        }

        // Recharge si le chemin OU les réglages d'import (.kmeta) ont changé depuis le dernier chargement.
        // GetLastWriteTimeUtc renvoie toujours la même date si le .kmeta n'existe pas : pas de rechargement inutile.
        var stamp = File.GetLastWriteTimeUtc(AssetMeta.PathFor(resolved));

        if (audio == IntPtr.Zero || loadedPath != ClipPath || stamp != loadedMetaStamp)
        {
            if (audio != IntPtr.Zero) AudioManager.DestroyAudio(audio);
            audio = AudioManager.LoadAudioAsset(ClipPath);   // applique mode de chargement + volume par défaut
            loadedPath = ClipPath;
            loadedMetaStamp = stamp;
        }

        if (audio == IntPtr.Zero)
        {
            Logger.Warning($"[AudioSourceComponent] Échec du chargement : {ClipPath}");
            return;
        }

        if (track == IntPtr.Zero)
            track = AudioManager.CreateTrack();

        AudioManager.SetTrackVolume(track, Volume);
        AudioManager.SetTrackPitch(track, Pitch);
        AudioManager.PlayTrack(track, audio, Loop);

        if (Spatial2D && gameObject != null)
        {
            var worldPos = gameObject.transform.WorldPosition;
            var cameraPos = Camera.Main != null ? Camera.Main.transform.WorldPosition : default;

            // Application directe de la position relative au démarrage
            AudioManager.SetTrackPosition(track, worldPos.X - cameraPos.X, worldPos.Y - cameraPos.Y);
        }
        else
        {
            AudioManager.ClearTrackPosition(track);
        }
    }

    public void Stop()
    {
        if (track != IntPtr.Zero) AudioManager.StopTrack(track);
    }

    public void Pause()
    {
        if (track != IntPtr.Zero) AudioManager.PauseTrack(track);
    }

    public void Resume()
    {
        if (track != IntPtr.Zero) AudioManager.ResumeTrack(track);
    }

    public override void OnDestroy()
    {
        if (track != IntPtr.Zero)
        {
            AudioManager.DestroyTrack(track);
            track = IntPtr.Zero;
        }
        if (audio != IntPtr.Zero)
        {
            AudioManager.DestroyAudio(audio);
            audio = IntPtr.Zero;
        }
    }
}
