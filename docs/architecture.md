# KoreEngine — Architecture

> **Référence technique** — Basé sur le code source du **18/10/2026** et mis à jour le **26/10/2026** *(passage aux mètres, formes de collider, rotation physique et collisions SAT — voir [`physics.md`](physics.md))*.  
> *Remplace la documentation du 09/09/2026 (Hub WPF, `GameObject.LocalPosition`, `InputManager`, `RectRenderer` et gravité globale obsolètes).*

---

## 1. Vue d'ensemble & Stack technique

**KoreEngine** est un moteur de jeu 2D écrit en **C# / .NET 10** doté d'un éditeur intégré façon Unity *(composants, hot-reload de scripts, sérialisation de scènes, prefabs)* et d'un lanceur multi-projets façon Unity Hub.

| Domaine | Technologie / Implémentation |
| :--- | :--- |
| **Rendu & Fenêtrage** | **SDL3** via `SDL3-CS` (paquets natifs Windows/Linux sélectionnés par `Condition="'$(OS)' == 'Windows_NT'"`) |
| **Audio, Images & Texte** | `SDL3_mixer`, `SDL3_image`, `SDL3_ttf` (`FontManager`) |
| **UI Éditeur** | **ImGui.NET 1.91.6.1** via un backend maison (`ImGuiBackend`) vers SDL3 |
| **UI Hub** | Mini-toolkit maison directement sur `SDL_Renderer` + `SDL3_ttf` *(sans WPF ni ImGui — voir `docs/hub-and-build.md`)* |
| **Scripting & Hot-Reload** | **Roslyn** (`Microsoft.CodeAnalysis.CSharp`, dans `Runtime`) + `AssemblyLoadContext` collectible |

---

## 2. Structure de la solution

La solution `KoreEngine.slnx` est découpée en **trois projets** avec une dépendance stricte à sens unique (`Editor` → `Runtime`, tandis que `Hub` reste totalement indépendant) :

```text
KoreEngine/
├── KoreEngine.slnx
├── Directory.Build.props             # VersionPrefix unique (1.0.0) → AssemblyVersion / FileVersion
├── KoreEngine.Runtime/               # Library — Core, Components, Rendering, Physics, Assets, Scenes...
├── KoreEngine.Editor/                # Library — Éditeur ImGui (ProjectReference vers Runtime)
├── KoreEngine.Hub/                   # WinExe SDL — Launcher multi-projets ("Kore Engine Hub")
└── docs/
```

* **`KoreEngine.Runtime.csproj`** : Embarque les packages `SDL3-CS` (base, Image, Mixer, Shadercross, TTF) et Roslyn (`CopyLocalLockFileAssemblies=true`). Ne référence **jamais** `Editor` (la communication passe par des événements comme `SceneManager.OnSceneChanging`).
* **`KoreEngine.Editor.csproj`** : Ajoute `ImGui.NET` et référence `Runtime` (SDL3 arrive transitivement). Tout code réservé à l'éditeur (surveillance de fichiers, appels `dotnet`) reste ici afin de ne pas alourdir les jeux exportés.
* **`KoreEngine.Hub.csproj`** : Utilise uniquement `SDL3-CS`, Image et TTF *(police `Fonts/RobotoMono-VariableFont_wght.ttf` copiée à côté de l'exécutable)*. Il génère des fichiers texte et pilote `dotnet` en sous-processus.

### Projets générés, distribution et versionnement
* **Autonomie** : Chaque projet généré est son propre éditeur (`new EditorWindow(name, 1280, 720).Run()` dans `Program.cs`), le mode Play s'exécutant dans la même fenêtre. Un sous-projet `Player/` headless (sans ImGui) sert à exporter l'exécutable final.
* **Dépendances binaires** : Un projet référence `Runtime.dll` et `Editor.dll` via `<HintPath>`. `ProjectScaffolder.CopyEngineDependencies` copie les DLL et les binaires natifs (`runtimes/{rid}/native/*`) **à la racine** à côté de l'exécutable. Cette copie n'est pas automatique : elle est synchronisée par `EditorLauncher.SyncEngineDependencies` (`RefreshDependencies`) **avant chaque lancement** depuis le Hub *(le moteur doit avoir été recompilé au préalable)*.
* **Versionnement** : `ProjectInfoService.GetEngineVersion` lit le `FileVersion` du `KoreEngine.Runtime.dll` présent dans le `bin/Debug/net10.0` de **chaque projet** afin d'afficher la version réellement utilisée.

---

## 3. Organisation des dossiers et conventions

La quasi-totalité des types réside dans le **namespace plat `KoreEngine`** (seules exceptions : `KoreEngine.UI`, `KoreEngine.Editor` et `KoreEngine.Hub.*`) : les scripts de jeu n'ont besoin que de `using KoreEngine;`. Chaque fichier regroupe un sous-système cohérent (jusqu'à ~600 lignes), et les panneaux d'éditeur volumineux utilisent des classes partielles (`Classe.Theme.cs`).

```text
KoreEngine.Runtime/
├── Application/    # GameLoop.cs (boucle du Player), ProjectSettings, Time, Input, KeyCode
├── Assets/         # Assets.cs : AssetMeta/AssetPaths, import, TextureCache, FontManager, PrefabManager
├── Audio/          # Audio.cs : AudioManager, AudioSource
├── Components/
│   ├── Animation/  # Animator.cs (+ AnimationBinder), AnimationClip.cs (+ AnimatorController)
│   ├── Lighting/   # Lights.cs : DirectionalLight, PointLight, SpotLight, SceneLighting
│   ├── Rendering/  # Camera.cs, Renderers.cs (RenderableComponent, SpriteRenderer, MeshRenderer, ParticleSystem)
│   └── UI/         # UI.cs : RectTransform, UICanvas/UIContext, UIElement/UIImage/UIText, UIButton
├── Core/           # GameObject.cs (attributs, Component, GameObject, Transform), InspectorField.cs (+ KoreEvent)
├── Diagnostics/    # Logger.cs : Logger, FileLogger (player.log), Gizmo
├── Mathematics/    # Math.cs : Vector2/3, Color, Rectangle, Math, Math3D
├── Physics/        # Physics.cs (Physics, Collider, PhysicsBody, ContactSolver...), CollisionSystem.cs, ShapeCollision.cs
├── Rendering/      # Renderer.cs, Gpu.cs, Mesh, MeshPass, ShadowPass, Skybox, SpriteBatch, PostProcessor
│   └── Shaders/    # Material.cs (+ MaterialParamSet, ShaderParams), Shader.cs (+ ShaderCache, ShaderTemplate)
└── Scenes/         # Scene.cs (Scene + SceneManager + SceneEnvironment), SceneSerializer.cs

KoreEngine.Editor/
├── Build/  Scripting/   # BuildService (+ EnginePaths) ; ScriptCompiler (+ ScriptWatcher, ShaderWatcher)
├── Panels/              # Hierarchy, UIEditor, GameConsolePanels ; ScenePanel.* ; Inspector/ Project/ Timeline/
├── EditorWindow.cs, EditorCommon.cs   # EditorSelection, ProjectContext, EditorIcons, Widgets, EditorCamera
└── ExternalEditor.cs, ImGuiBackend.cs, Program.cs
```

---

## 4. Boucles d'exécution

### Boucle de l'éditeur (`EditorWindow.Run`)
1. **Entrées** : `Input.NewFrame()`, `SDL.PollEvent` transmis à ImGui, puis à `Input.HandleEvent` uniquement si ImGui ne capture pas le clavier *(fermeture → popup de confirmation)*.
2. **Temps & fichiers** : Calcul de `dt` (clampé entre `0.0001` et `1/30` s) et mise à jour de `ScriptWatcher.Update`.
3. **ImGui & raccourcis** : `NewFrame` et raccourcis éditeur *(voir `editor-guide.md`)*.
4. **Transitions** : `SceneManager.ApplyPendingScene()` puis `ScriptWatcher.FinalizeUnloadIfPending()`.
5. **Simulation** *(si `Playing`, hors pause ou sur Step)* : `GamePanel.BindUiSize()` suivi de `SceneManager.Update(dt)`.
6. **Rendu** : Rendu de la **Scene view** dans sa `RenderTexture`, rendu de la **Game view** dans sa `RenderTexture`, puis rendu final de la fenêtre (dockspace, panneaux, ImGui, `Present`).

#### Viewports Scene et Game
* **Scene (`ViewportPanel`)** : Utilise toujours `EditorCamera` avec gizmos et sélection au clic, même en mode Play *(Pan = clic molette, Zoom = Ctrl + molette de `0.05` à `20`)*.
* **Game (`GamePanel`)** : Utilise toujours `scene.Camera` avec sa couleur de fond. Permet de choisir la résolution : *Free*, `1920x1080`, `1280x720` ou `1024x768` *(ratio conservé avec bandes noires)*.
* **Synchronisation UI/Souris** : `SceneManager.ViewportWidth/Height` et `ViewportMouseX/Y/InBounds` sont partagés. **Le Game view est l'unique propriétaire de la souris** ; avant la simulation, `GamePanel.BindUiSize()` rétablit la taille UI du Game view *(modifiée pendant le rendu du Scene view)*.
* **Points d'attention** : La scène est rendue **deux fois par frame** *(sans impact tant que `Render()` est sans effet de bord)*. De plus, `GamePanel.RenderScene` met à jour `Camera.ViewWidth/ViewHeight` même en édition, ce qui modifie ces valeurs sérialisées dans le `.kscene` lors d'un redimensionnement du panneau.

### Boucle du jeu buildé (`GameLoop`)
Sans ImGui ni mode édition, avec rendu direct à l'écran :
* Le constructeur crée la fenêtre, le `Renderer` et appelle `TextureCache.Init` — **il doit impérativement être instancié avant `SceneManager.LoadScene`**, faute de quoi les textures chargées durant la désérialisation restent nulles.
* `Run()` exécute `ApplyPendingScene` → `NotifyStart`, puis boucle sur : entrées → redimensionnement → `ApplyPendingScene` → `UpdateViewportState()` *(taille fenêtre, souris, `Camera.ViewWidth/Height`)* → `SceneManager.Update(dt)` → `Clear` / `Render` / `Present`.

---

## 5. Hot-Reload des scripts

```text
Assets/**/*.cs ──▶ ScriptWatcher (1.5s) ──▶ ScriptCompiler (Roslyn) ──▶ ScriptsContext (ALC)
                                                                                 │
InspectorPanel (invalidé) ◀── Main Thread (Apply & Unload) ◀── SceneManager (Save & Reload)
```

1. **Détection** : `ScriptWatcher` surveille `Assets/**/*.cs` via `FileSystemWatcher` avec un debounce de `1.5 s` (`BuildDelay`).
2. **Compilation** : `ScriptCompiler.CompileAsync` compile en arrière-plan via Roslyn (`OptimizationLevel.Debug`) en référençant les assemblies chargés.
3. **Isolation** : En cas de succès, un nouvel `AssemblyLoadContext` collectible (`ScriptsContext`) est créé ; l'ancien passe en `_pendingUnloadContext`.
4. **Rechargement** : `OnCompileSuccess` sauvegarde la scène courante et prépare son rechargement (`next`). Sur le thread principal, `ApplyPendingScene()` bascule la scène puis `FinalizeUnloadIfPending()` tente de décharger l'ancien contexte *(jusqu'à 10 `GC.Collect()`, avertissement en cas d'échec)*.
5. **Éditeur & Diagnostics** : `InspectorPanel.componentTypes` est invalidé pour rafraîchir *Add Component*. Les erreurs de compilation passent par `Logger.Error(message, fichier, ligne)` ; un double-clic dans la Console ouvre le fichier à la bonne ligne via `ExternalEditor.OpenFileAtLine` *(Visual Studio via `vswhere`/`devenv`, sinon éditeur par défaut de l'OS)*.

---

## 6. Scènes, Prefabs et Cycle de vie

### `SceneManager` & `Scene`
* **`SceneManager`** *(statique)* : Gère `AssetsDirectory` *(par défaut `AppContext.BaseDirectory/Assets`, remplacé par l'éditeur au démarrage)*, indexe tous les `.kscene` via `ScanAndRegisterScenes()` *(en cas de doublon de nom, avertissement et la dernière scène l'emporte)*, et expose `LoadScene`, `LoadSceneFromFile`, `UnloadScene`, `NotifyPathRenamed`, `SaveLocked` *(bloque la sauvegarde pendant le Play)* et l'événement `OnSceneChanging`.
* **`Scene`** : Contient `RootObjects`, `AllObjects`, `Collisions` et `Camera` *(le getter lève une exception sans caméra ; `FindCamera()` sélectionne la première trouvée ou crée « Main Camera »)*. `Update(dt)` s'exécute en **trois passes** : composants hors physique → `PhysicsBody` → `Collisions.Update`.

### Sérialisation (`.kscene` / `.kprefab`) et Prefabs
Le format utilise des blocs à accolades en `InvariantCulture` (`Object: obj_N { ... Component: Type { ... } }`) précédés, pour les scènes, d'un en-tête facultatif (`Scene: Nom`, `Skybox.*`, `EditorView.*` restauré uniquement à l'ouverture d'une *autre* scène).

* **Champs pris en charge** : Champs publics d'instance non `readonly` (`int`, `float`, `double`, `bool`, `string`, `byte`, `long`, `Vector2`, `Rectangle`, `Color`, enums) hors `[NonSerialized]`.
* **Références & Ressources** : Les références `GameObject`/`Component` sont écrites `@obj_2` ou `@obj_2:Camera` *(omises si externes à la scène/sous-arbre)*. Une chaîne `TexturePath` charge automatiquement le champ `IntPtr Texture` via `TextureCache`.
* **`KoreEvent` & Hooks** : Les listeners persistants d'un `KoreEvent` sont sérialisés nativement (`OnClick.Listener: Cible|Composant|Méthode|Argument`, échappés via `Uri.EscapeDataString`). Les composants complexes peuvent surcharger `Serialize()` / `Deserialize(List<string>)`.
* **Ordre de chargement (`LoadObjectsInto`)** :
  1. Création des `GameObject` vides ;
  2. Création des composants et application des champs (`ApplyFields`) ;
  3. Ajout d'un `Transform` par défaut si manquant ;
  4. Rétablissement de la hiérarchie via `Transform.AttachToParentKeepLocal` *(pour conserver les coordonnées locales du fichier)* ;
  5. Résolution des références `@obj_N`.
* **Prefabs & Clonage** : `PrefabManager` (`PrefabFiles`, `Save`, `Instantiate`) et `GameObject.Instantiate` reposent sur la même sérialisation d'arborescence *(les références externes au sous-arbre cloné ne sont pas copiées)*. `Assets/ProjectSettings.txt` stocke quant à lui `StartupScene`.

### Cycle de vie des composants
* **`Start()`** : Appelé une seule fois au passage de `Playing` à `true` (ou juste après le chargement de la scène de démarrage dans un jeu buildé).
* **`OnDestroy()`** : Appelé lors du retrait d'un composant ou de la suppression d'un objet/scène. **Attention :** lors d'un `GameObject.Destroy()`, `OnDestroy()` peut être invoqué **plusieurs fois** sur un même composant — il doit donc être **idempotent** *(comme dans `AudioSource`)*.

---

## 7. Espace, Physique et Collisions

### Coordonnées et `Transform`
* **Repère** : Unités en **mètres** (`Renderer.PixelsPerUnit = 100`), axe **Y vers le haut** (`Vector2.Up = (0, 1)`), rotations en **degrés dans le sens anti-horaire positif**. La conversion vers l'écran (Y vers le bas) est isolée dans `Camera.WorldToScreen` / `ScreenToWorld`.
* **`Transform`** : Composant `[UnremovableComponent]` présent sur chaque `GameObject`. Expose les valeurs locales (`Position`, `Rotation`, `Scale`), les propriétés monde calculées (`WorldPosition`, `WorldRotation`, `WorldScale`), `SetParent` *(conserve la position monde)*, `Translate` et `Rotate`.

### Physique et `CollisionSystem` *(détails dans [`physics.md`](physics.md))*
* **`PhysicsBody`** : `Velocity`, `IsStatic`, `GravityScale` (1), `Friction` (amortissement horizontal), `SurfaceFriction` (0,4, Coulomb), `Mass` (1), `Restitution` (0), `MaxFallSpeed`, `FreezeRotation` (`true` par défaut), `AngularVelocity`, `AngularDrag` (0,05), `ApplyForce` / `ApplyImpulse`.
* **`CollisionSystem`** : Pipeline hybride $O(n^2)$ combinant **Swept AABB** *(boîtes alignées sans rotation physique)* et **SAT** *(OBB, cercle, capsule avec points de contact et impulsions)*. **Les deux colliders d'une paire doivent posséder un `PhysicsBody`** *(y compris pour les triggers et les murs statiques)*, sinon la paire est ignorée.
* **Callbacks** : `OnCollision(Collider)` et `OnTriggerEnter(Collider)` sont virtuels sur `Component` et appelés à chaque frame de chevauchement *(sans normale ni profondeur de pénétration)*.

> **⚠️ Limites connues (Physique)**
> * **Gravité dépendante de la masse** : `Physics.CalculatePhysics` applique `Velocity.Y += gravity * GravityScale * Mass * dt` (`gravity = -9.81f`).
> * **Objets physiques enfants** : `PhysicsBody` et `CollisionSystem` modifient `transform.Position` *(local)* alors que `Collider.Bounds` lit `WorldPosition` — la position du parent est ignorée lors de la résolution.

---

## 8. Systèmes complémentaires & Points d'attention

* **Animation** : `AnimationStateMachine` gère les états, transitions (`Func<bool>`) et `Animation.FromStrip`.
  * **⚠️ Bug connu** : `SpriteRenderer.Render` écrase actuellement le `SourceRect` de la frame courante par `(0, 0, FrameSize)` — la machine d'états avance, mais seule la première frame est affichée *(voir `components-reference.md`)*.
* **UI (`KoreEngine.UI`)** : `UICanvas` (référence 1920×1080 mise à l'échelle selon `SceneManager.ViewportWidth/Height`), `UIElement`, `UIImage` et `UIButton` *(3 états visuels + `KoreEvent OnClick`)*. Sans `ViewportWidth/Height` renseigné, l'échelle vaut `0` et l'UI est invisible.
* **`KoreEvent`** : Résout les méthodes publiques d'instance `void` *(0 ou 1 paramètre `string`/`int`/`float`/`bool`)* **par nom d'objet à chaque appel** *(robuste au hot-reload ; en cas d'homonymes, le premier objet est retenu)*.
* **Input** : Classe statique `Input` (`NewFrame`, `HandleEvent`, `GetKey`, `GetKeyDown`, `GetKeyUp`, `GetAnyKey*`).
  * **⚠️ Comportement actuel** : `GetKey(k)` n'est vrai que lors de la réception d'un événement clavier (et de l'auto-répétition OS), `GetKeyDown(k)` reste vrai **indéfiniment** après la première pression (`keysDown` n'est jamais vidé), et `GetKeyUp(k)` reste toujours faux *(voir `components-reference.md`)*.
* **Rendu & Ressources** :
  * `Renderer` (`DrawRect*`, `DrawTexture*`, conversion mètres/pixels via `PixelsPerUnit = 100`) et `RenderTexture` (`BeginRender` / `EndRender`).
  * `TextureCache` : met aussi en cache les échecs (`IntPtr.Zero`) et ré-enracine les chemins `/Assets/` et `/Packages/` via `Resolve(path)` pour les jeux buildés.
  * `FontManager` (`SDL3_ttf`, recrée une texture à chaque `DrawText`) et `AudioManager` (`SDL3_mixer`, `Init()`/`Quit()` appelés par l'éditeur mais **pas** par `GameLoop`).
* **Types mathématiques** : `Vector2` (`struct float`), `Rectangle` (`struct float` en mètres, où `Y` est le bord bas et `Bottom = Y + Height` le bord haut en espace monde) et `Color` (`class` RGB sans alpha).
* **Build joueur** : Trois implémentations coexistent, une seule est reliée au bouton **Build** de l'éditeur *(voir `docs/hub-and-build.md`)*.