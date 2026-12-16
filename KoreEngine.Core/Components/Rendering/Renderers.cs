using System.Drawing;
using SDL3;

namespace KoreEngine;

/// <summary>
/// Base des composants qui dessinent dans le monde (SpriteRenderer, ParticleSystem...).
/// Ils ne sont plus dessinés dans l'ordre de la hiérarchie : la caméra les rassemble, élimine ceux qui sont
/// hors champ (culling), les trie par Sorting Layer puis Order in Layer, puis les dessine (voir RenderQueue).
/// </summary>
public abstract class RenderableComponent : Component
{
    /// <summary>Nom du Sorting Layer (voir SortingLayers). Les layers plus bas dans la liste sont dessinés par-dessus.</summary>
    public string SortingLayer = "Default";

    /// <summary>Ordre dans le Sorting Layer : le plus grand est dessiné au-dessus.</summary>
    public int SortingOrder = 0;

    /// <summary>
    /// Rectangle englobant en unités monde, pour le culling. Retourner false = toujours dessiné
    /// (étendue inconnue ou changeante, comme des particules).
    /// </summary>
    public virtual bool TryGetWorldBounds(out RectangleF bounds)
    {
        bounds = default;
        return false;
    }
}

public enum FilteringMode
{
    Nearest = 0,
    PixelArt = 1,
    Linear = 2
}

public class SpriteRenderer : RenderableComponent
{
    public IntPtr Texture;
    public string TexturePath = "";

    public int Frame = -1;                    // -1 = texture entière ; >= 0 : frame de la grille FrameSize (ligne par ligne)
    public Color Color = Color.White;         // teinte et opacité (0-255)

    /// <summary>Nombre de colonnes de la grille de frames (largeur de texture / FrameSize.X).</summary>
    public int Columns
    {
        get
        {
            if (Texture == IntPtr.Zero) return 1;
            GpuTexture.GetSize(Texture, out int tw, out _);
            return Math.Max(1, (int)(tw / Math.Max(1f, FrameSize.X)));
        }
    }

    // Taille d'une frame sur la texture (en pixels)
    public Vector2 FrameSize = new Vector2(16, 16);

    Vector2 Size = Vector2.One; // Taille en mètres (pour le rendu)

    /// <summary>Matériau (.kmat) appliqué au sprite ; vide = rendu normal.</summary>
    public string MaterialPath = "";

    /// <summary>Surcharges des paramètres du matériau pour cet objet : "Nom=v1/v2|Nom2=v" (vide = valeurs du matériau).</summary>
    public string MaterialParams = "";

    // Décodage des surcharges, valeurs prêtes pour le GPU et champs d'Inspector : voir MaterialParamSet
    MaterialParamSet? paramSet;

    MaterialParamSet ParamSet
    {
        get
        {
            paramSet ??= new MaterialParamSet { Changed = value => MaterialParams = value };
            paramSet.Text = MaterialParams;   // se resynchronise si le champ a changé (chargement de scène, annulation...)
            return paramSet;
        }
    }

    /// <summary>
    /// Éclairé par les lumières de la scène (soleil, points, spots). Sans aucune lumière dans la scène, le sprite garde
    /// sa pleine luminosité ; décocher pour qu'il ignore les lumières (effets lumineux, décors fixes...).
    /// </summary>
    public bool Lit = true;

    public bool FlipX = false;
    public bool FlipY = false;

    public override IEnumerable<InspectorField> GetInspectorFields()
    {
        yield return new TextureField { Label = "Texture", Get = () => (Texture, TexturePath), Set = (tex, path) => { Texture = tex; TexturePath = path; } };

        yield return new ColorField { Label = "Color", Get = () => Color, Set = c => Color = c };

        yield return new Bool2Field { Label = "Flip", GetFirst = () => FlipX, GetSecond = () => FlipY, Set = (x, y) => { FlipX = x; FlipY = y; } };

        yield return new Vector2Field { Label = "Frame Size (px)", Get = () => FrameSize, Set = v => FrameSize = v, Min = 1, Max = float.MaxValue };

        yield return new IntField { Label = "Frame", Get = () => Frame, Set = v => Frame = v, Min = -1, Max = int.MaxValue };

        yield return new EnumField
        {
            Label = "Sorting Layer",
            Names = SortingLayers.Names.ToArray(),
            Get = () => SortingLayers.IndexOf(SortingLayer),
            Set = i => SortingLayer = SortingLayers.Names[Math.Clamp(i, 0, SortingLayers.Names.Count - 1)]
        };

        yield return new IntField { Label = "Order in Layer", Get = () => SortingOrder, Set = v => SortingOrder = v, Min = -32768, Max = 32767 };

        yield return new BoolField { Label = "Lit", Get = () => Lit, Set = v => Lit = v };

        yield return new AssetPathField { Label = "Material", Extensions = new[] { ".kmat" }, Get = () => MaterialPath, Set = v => MaterialPath = v };

        var material = string.IsNullOrEmpty(MaterialPath) ? null : MaterialCache.Get(MaterialPath);
        if (material == null) yield break;

        foreach (var field in ParamSet.CreateFields(material))
            yield return field;
    }

    public override bool TryGetWorldBounds(out System.Drawing.RectangleF bounds)
    {
        bounds = default;
        if (Texture == IntPtr.Zero || gameObject == null) return false;

        var pos = gameObject.transform.WorldPosition;
        var scale = gameObject.transform.WorldScale;
        float w = Size.X * scale.X, h = Size.Y * scale.Y;

        // Cercle englobant : le rectangle reste valable quelle que soit la rotation
        float r = 0.5f * MathF.Sqrt(w * w + h * h);
        bounds = new System.Drawing.RectangleF(pos.X - r, pos.Y - r, 2f * r, 2f * r);
        return true;
    }

    public override void Render(Renderer renderer, Camera? camera)
    {
        if (Texture == IntPtr.Zero) return;

        // Position et échelle monde (en MÈTRES)
        var pos = gameObject.transform.WorldPosition;
        var scale = gameObject.transform.WorldScale;

        // Dimensions finales en mètres
        float w = Size.X * scale.X;
        float h = Size.Y * scale.Y;

        // Calcul du centre en mètres
        float x = pos.X;
        float y = pos.Y;

        double angle = -gameObject.transform.WorldRotation;

        var material = string.IsNullOrEmpty(MaterialPath) ? null : MaterialCache.Get(MaterialPath);
        var shader = material?.Shader;
        if (shader != null)
        {
            var data = ParamSet.BuildUniforms(material!, camera?.ViewWidth ?? 0, camera?.ViewHeight ?? 0);
            if (data != null) shader.SetUniforms(data);
        }

        // Éclairage : seulement avec une caméra (il faut des positions monde) ; sans lumière dans la scène, rien ne change
        renderer.SetSpriteShader(shader, Lit && camera != null);
        if (shader != null) renderer.ClearSdlError();

        if (Frame >= 0)
        {
            int fw = Math.Max(1, (int)FrameSize.X), fh = Math.Max(1, (int)FrameSize.Y);
            int cols = Columns;
            var src = new Rectangle((Frame % cols) * fw, (Frame / cols) * fh, fw, fh);

            if (camera != null) renderer.DrawTexturePart(Texture, src, x, y, w, h, Color, FlipX, FlipY, angle, camera);
            else renderer.DrawTexturePart(Texture, src, x, y, w, h, Color, FlipX, FlipY, angle);
        }
        else
        {
            if (camera != null)
                renderer.DrawTexture(Texture, x, y, w, h, Color, FlipX, FlipY, angle, camera);
            else
                renderer.DrawTexture(Texture, x, y, w, h, Color, FlipX, FlipY, angle);
        }

        // Les uniforms sont capturés par le batch au moment du draw : pas de flush forcé, les sprites partageant
        // le même shader et les mêmes valeurs restent regroupés dans un seul draw call.
        renderer.SetShader(null);
    }
}

/// <summary>
/// Dessine une primitive 3D (cube, sphère, plan, cylindre) avec la matrice monde du Transform.
/// Couleur * texture, éclairée par la DirectionalLight de la scène, avec test de profondeur.
/// </summary>
public class MeshRenderer : RenderableComponent
{
    public PrimitiveMesh Mesh = PrimitiveMesh.Cube;

    public IntPtr Texture;
    public string TexturePath = "";

    public Color Color = Color.White;

    /// <summary>0 = mat (pas de reflet), 1 = poli (reflet très net et fort).</summary>
    [Range(0f, 1f)] public float Smoothness = 0.25f;

    /// <summary>Projette son ombre sur les autres objets.</summary>
    public bool CastShadows = true;

    /// <summary>Reçoit les ombres des autres objets.</summary>
    public bool ReceiveShadows = true;

    /// <summary>
    /// Matériau (.kmat) : la Fragment() de son shader remplace la couleur de surface (texture * teinte). L'éclairage, les ombres
    /// et le reflet restent ceux du moteur. Vide = rendu normal.
    /// </summary>
    public string MaterialPath = "";

    /// <summary>Surcharges des paramètres du matériau pour cet objet : "Nom=v1/v2|Nom2=v" (vide = valeurs du matériau).</summary>
    public string MaterialParams = "";

    MaterialParamSet? paramSet;

    MaterialParamSet ParamSet
    {
        get
        {
            paramSet ??= new MaterialParamSet { Changed = value => MaterialParams = value };
            paramSet.Text = MaterialParams;   // se resynchronise si le champ a changé (chargement de scène, annulation...)
            return paramSet;
        }
    }

    public override void Render(Renderer renderer, Camera? camera)
    {
        if (camera == null || gameObject == null) return;

        var material = string.IsNullOrEmpty(MaterialPath) ? null : MaterialCache.Get(MaterialPath);
        var shader = material?.Shader;
        if (shader != null)
        {
            var data = ParamSet.BuildUniforms(material!, camera.ViewWidth, camera.ViewHeight);
            if (data != null) shader.SetUniforms(data);
        }

        renderer.DrawMesh(Meshes.Get(Mesh), transform.WorldMatrix, camera, Color, Texture, Smoothness, CastShadows, ReceiveShadows, shader);
    }

    public override IEnumerable<InspectorField> GetInspectorFields()
    {
        yield return new EnumField
        {
            Label = "Mesh",
            Names = Enum.GetNames<PrimitiveMesh>(),
            Get = () => (int)Mesh,
            Set = i => Mesh = (PrimitiveMesh)i
        };

        yield return new TextureField { Label = "Texture", Get = () => (Texture, TexturePath), Set = (tex, path) => { Texture = tex; TexturePath = path; } };

        yield return new ColorField { Label = "Color", Get = () => Color, Set = c => Color = c };
        yield return new FloatField { Label = "Smoothness", Get = () => Smoothness, Set = v => Smoothness = v, Min = 0f, Max = 1f };
        yield return new BoolField { Label = "Cast Shadows", Get = () => CastShadows, Set = v => CastShadows = v };
        yield return new BoolField { Label = "Receive Shadows", Get = () => ReceiveShadows, Set = v => ReceiveShadows = v };

        yield return new AssetPathField { Label = "Material", Extensions = new[] { ".kmat" }, Get = () => MaterialPath, Set = v => MaterialPath = v };

        var material = string.IsNullOrEmpty(MaterialPath) ? null : MaterialCache.Get(MaterialPath);
        if (material != null)
            foreach (var field in ParamSet.CreateFields(material))
                yield return field;

        yield return new EnumField
        {
            Label = "Sorting Layer",
            Names = SortingLayers.Names.ToArray(),
            Get = () => SortingLayers.IndexOf(SortingLayer),
            Set = i => SortingLayer = SortingLayers.Names[Math.Clamp(i, 0, SortingLayers.Names.Count - 1)]
        };

        yield return new IntField { Label = "Order in Layer", Get = () => SortingOrder, Set = v => SortingOrder = v, Min = -32768, Max = 32767 };
    }
}

// Structure représentant une particule individuelle
public struct Particle
{
    public Vector2 Position;
    public Vector2 Velocity;
    public Color CurrentColor;
    public float Size;
    public float LifeTime;     // Durée de vie restante
    public float MaxLifeTime;  // Durée de vie totale initiale
    public bool IsActive;
}

public class ParticleSystem : RenderableComponent
{
    public IntPtr Texture;
    public string TexturePath = "";
    public int MaxParticles = 100;
    public float EmissionRate = 10f; // Particules par seconde

    public float ParticleLifetime = 2f; // Secondes

    public float ParticleSize = 1f;
    public float ParticleSizeRandomness = 0.2f; // Facteur de randomisation pour la taille

    public Color ParticleColor = Color.White;

    public Vector2 ParticleVelocity = new(0, -1); // Vitesse par défaut
    public float ParticleVelocityRandomness = 0.5f; // Facteur de randomisation pour la vitesse

    // Liste interne des particules
    private List<Particle> _particles;
    private float _emissionTimer = 0f;
    private Random _random = new();

    public ParticleSystem()
    {
        _particles = new List<Particle>(MaxParticles);
        // Pré-allouer les particules pour éviter le garbage collection en jeu
        for (int i = 0; i < MaxParticles; i++)
        {
            _particles.Add(new Particle { IsActive = false });
        }
    }

    public override void Update()
    {
        // 1. Mise à jour des particules existantes
        for (int i = 0; i < _particles.Count; i++)
        {
            var p = _particles[i];
            if (!p.IsActive) continue;

            // Réduire la durée de vie
            p.LifeTime -= Time.deltaTime;
            if (p.LifeTime <= 0f)
            {
                p.IsActive = false;
                _particles[i] = p;
                continue;
            }

            // Mettre à jour la position en fonction de la vitesse
            p.Position += p.Velocity * Time.deltaTime;

            // Optionnel : faire varier la couleur ou l'opacité selon la vie restante
            // float lifeRatio = p.LifeTime / p.MaxLifeTime;
            // p.CurrentColor = ...

            _particles[i] = p;
        }

        // 2. Émission de nouvelles particules
        _emissionTimer += Time.deltaTime;
        float emissionInterval = 1f / EmissionRate;

        while (_emissionTimer >= emissionInterval)
        {
            _emissionTimer -= emissionInterval;
            EmitParticle();
        }
    }

    private void EmitParticle()
    {
        // Trouver une particule inactive dans la liste
        int inactiveIndex = _particles.FindIndex(p => !p.IsActive);
        if (inactiveIndex == -1) return; // Plus de place dispo

        // Récupérer la position du GameObject parent
        // Supposons ici qu'on émet depuis (0,0) ou la position du composant
        Vector2 spawnPosition = transform.Position;

        // Appliquer un peu d'aléa sur la vitesse
        float randomVelFactor = 1f + (float)(_random.NextDouble() * 2.0 - 1.0) * ParticleVelocityRandomness;
        Vector2 finalVelocity = ParticleVelocity * randomVelFactor;

        // Appliquer un peu d'aléa sur la taille
        float randomSizeFactor = 1f + (float)(_random.NextDouble() * 2.0 - 1.0) * ParticleSizeRandomness;
        float finalSize = Math.Max(0.1f, ParticleSize * randomSizeFactor);

        // Activer et initialiser la particule
        _particles[inactiveIndex] = new Particle
        {
            Position = spawnPosition,
            Velocity = finalVelocity,
            CurrentColor = ParticleColor,
            Size = finalSize,
            LifeTime = ParticleLifetime,
            MaxLifeTime = ParticleLifetime,
            IsActive = true
        };
    }

    public override void Render(Renderer renderer, Camera? camera)
    {
        foreach (var p in _particles)
        {
            if (!p.IsActive) continue;

            if (Texture != IntPtr.Zero)
            {
                // Si une texture est assignée, on utilise la méthode DrawTexture
                // On centre la texture sur la position (p.Position.X - w/2, etc.) si besoin
                float w = p.Size;
                float h = p.Size;
                renderer.DrawTexture(
                    Texture,
                    p.Position.X - (w / 2), // Centre X du GameObject
                    p.Position.Y + (h / 2), // Centre Y du GameObject
                    w,
                    h,
                    p.CurrentColor,
                    camera: camera
                );
            }
            else
            {
                // Fallback si pas de texture (dessin de base)
                renderer.DrawRect(p.Position.X, p.Position.Y, p.Size, p.Size, p.CurrentColor, (byte)p.CurrentColor.A);
            }
        }
    }
}
