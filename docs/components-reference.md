# KoreEngine — Référence des Components

> **Référence API** — Basé sur le code source du **18/10/2026** et mis à jour le **26/10/2026** *(unités en **mètres**, `Collider` multi-formes, rotation physique dans `PhysicsBody`, suppression de `IsGrounded` — voir [`physics.md`](physics.md))*.
>
> *Tous les types résident dans le namespace `KoreEngine`, à l'exception des composants UI (`KoreEngine.UI`). Remplace la version du 09/09/2026 (`Transform` composant, `Owner` → `gameObject`, suppression de `RectRenderer`, `InputManager` → `Input` + `KeyCode`, `UIButton.OnClick` en `KoreEvent`).*

---

## 1. Noyau : `Component`, `GameObject` & `Transform`

### `Component` *(classe de base)*

| Membre | Rôle |
| --- | --- |
| `GameObject gameObject` | Objet propriétaire *(setter interne)*. |
| `Transform transform` | Raccourci vers `gameObject.transform`. |
| `virtual void Start()` | Exécuté une seule fois lorsque `Playing` passe à `true`. |
| `virtual void Update(float dt)` | Chaque frame de simulation *(si `Playing`, hors pause, ou sur Step)*. |
| `virtual void Render(Renderer, Camera?)` | Chaque frame de rendu, indépendamment de `Playing`. |
| `virtual void OnDestroy()` | Retrait du composant ou déchargement de scène. Libérer les ressources natives ici ; **doit être idempotent** *(peut être appelé plusieurs fois)*. |
| `virtual IEnumerable<InspectorField> GetInspectorFields()` | Vide par défaut → affichage automatique par réflexion dans l'Inspector. |
| `virtual IEnumerable<string> Serialize()` / `Deserialize(List<string>)` | Hooks de sérialisation personnalisée *(listes, structures complexes)*. |

#### Attributs (`Core/Attributes/`)

| Attribut | Effet |
| --- | --- |
| `[NonSerialized]` | Exclut le champ de la sérialisation **et** de l'auto-draw de l'Inspector. |
| `[HideInInspector]` | Masque le champ dans l'Inspector uniquement *(reste sérialisé)*. |
| `[Range(min, max)]` | Affiche un slider borné dans l'Inspector pour `float`, `int`, `byte` *(n'impose pas les bornes à l'exécution)*. |
| `[UnremovableComponent]` | Grise l'option *Remove Component* dans l'Inspector *(utilisé par `Transform`)*. |

### `GameObject`

| Membre | Rôle |
| --- | --- |
| `string Name` | Nom de l'objet dans la scène. |
| `Transform transform` | Raccourci direct *(lève `InvalidOperationException` s'il est absent)*. |
| `List<Component> Components` / `Scene? Scene` | Liste des composants attachés et scène parente. |
| `IReadOnlyList<GameObject> Children` | Enfants directs *(la liste `children` est publique ; le parent se lit via `transform.Parent`)*. |
| `GameObject(string? name = null)` | Crée l'objet **avec** un `Transform` par défaut *(le constructeur sans paramètre crée un objet vide pour le sérialiseur)*. |
| `AddComponent<T>(...)` / `RemoveComponent(Component)` | Ajoute un composant *(empêche tout doublon de `Transform`)* ou le retire en appelant `OnDestroy()`. |
| `GetComponent<T>()` / `GetComponent(Type)` | Retourne le premier composant assignable trouvé. |
| `Update(dt)` / `Render(...)` | Exécution récursive sur l'objet et ses enfants. |
| `Instantiate(Scene, Vector2? position = null)` | Clone récursivement l'objet et ses enfants *(voir section 6)*. |
| `Destroy()` | Appelle `OnDestroy`, détruit les enfants et retire l'objet de la scène. |

### `Transform` *(composant `[UnremovableComponent]`)*

| Membre | Rôle |
| --- | --- |
| `Vector2 Position` | Position **locale** *(relative au parent)*. |
| `float Rotation` | Rotation locale en degrés, **sens anti-horaire positif**. |
| `Vector2 Scale` | Échelle locale *(défaut `(1, 1)`)*. |
| `Vector2 WorldPosition` / `float WorldRotation` / `Vector2 WorldScale` | Propriétés en lecture seule composant l'échelle et la rotation du parent. |
| `GameObject? Parent` | Parent dans la hiérarchie *(lecture seule)*. |
| `SetParent(GameObject?, Scene?)` | Modifie le parent en **préservant** position, rotation et échelle monde *(`scene` requis pour les racines)*. |
| `IsDescendantOf(GameObject)`, `Translate(Vector2)`, `Rotate(float)` | Utilitaires de hiérarchie et de transformation locale. |

---

## 2. Scènes & Caméras

### `Scene` & `SceneManager` *(statique)*

* **`Scene`** : Expose `Name`, `RootObjects`, `AllObjects` *(aplati)*, `Collisions` (`CollisionSystem`), `Camera` *(lève une exception si absente ; `FindCamera()` sélectionne la première ou crée « Main Camera »)*, `Add`/`Remove`, `Start`, `Update(dt)` *(composants → `PhysicsBody` → `Collisions.Update`)*, `Render(Renderer)`, `RefreshColliders`, `RegisterColliders` et `DestroyAll`.
* **`SceneManager`** : Gère le cycle de vie des scènes (`Current`, `CurrentSceneName`, `CurrentScenePath`, `AssetsDirectory`, `SaveLocked`, `ScanAndRegisterScenes`, `SceneFiles`, `LoadScene`, `LoadSceneFromFile`, `SaveCurrentScene`, `ApplyPendingScene`, `Update`, `Render`, `NotifyStart`, `UnloadScene`, `NotifyPathRenamed`, `OnSceneChanging`) ainsi que l'état viewport partagé (`ViewportWidth/Height`, `ViewportMouseX/Y`, `ViewportMouseInBounds`).

### `Camera` *(et `EditorCamera`)*

| Membre | Rôle |
| --- | --- |
| `float Zoom` | Défaut `1` *(borné à `[1, 10]` dans l'Inspector, libre par code)*. |
| `int ViewWidth, ViewHeight` | Dimensions de vue en **pixels**, recalées chaque frame sur le Game view ou la fenêtre. |
| `Color Color` | Couleur de fond *(noir par défaut)*. |
| `virtual Vector2 Position` | Position en **mètres** (`transform.WorldPosition` si attachée à un objet ; écrit dans `transform.Position`). |
| `static Camera Main` | Dernière caméra assignée via `Scene.Camera`. |
| `WorldToScreen(Vector2)` / `ScreenToWorld(Vector2)` | Conversion monde *(mètres, Y vers le haut)* ↔ écran *(pixels, Y vers le bas)* selon `PixelsPerUnit × Zoom`. |
| `RectangleF BoundsMeters` | Rectangle visible en mètres (`ViewWidth / Zoom / PixelsPerUnit` × `ViewHeight / Zoom / PixelsPerUnit`). |

> **`EditorCamera`** *(namespace `KoreEngine.Editor`, hérite de `Camera`)* : Jamais attachée à un `GameObject`. `Reset()` replace la caméra en `(0, 0)` avec un zoom de `1`.

---

## 3. Rendu & Animation

### `SpriteRenderer`

| Membre | Rôle |
| --- | --- |
| `IntPtr Texture` / `string TexturePath` | Texture chargée via `TextureCache` *(picker `TextureField`)*. |
| `Vector2 Size` | Dimensions finales en **mètres** avant `WorldScale` *(défaut `1×1`)*. |
| `Vector2 FrameSize` | Taille d'une frame de spritesheet en **pixels** *(défaut `16×16`)*. |
| `bool FlipX, FlipY` | Miroir horizontal / vertical. |
| `FilteringMode Filtering` | `Nearest`, `PixelArt`, `Linear` *(défaut)*. |
| `AnimationStateMachine? StateMachine` | Machine d'états alimentée par l'`Animator`. |

Le rendu est centré sur `WorldPosition` avec `WorldScale` et `WorldRotation` *(signe inversé pour SDL afin de correspondre au sens trigonométrique de la physique)*.

> **⚠️ Bug connu — Animation de spritesheet**
> `SpriteRenderer.Render` écrase actuellement le `SourceRect` de la frame courante par `(0, 0, FrameSize.X, FrameSize.Y)` avant de dessiner. La machine d'états avance correctement, mais seule la première frame de la feuille est affichée.

### `Animator` & Machine d'états

* **Types de base** : `AnimationFrame` (`SourceRect`, `Duration`), `Animation` (`Name`, `Frames`, `Loop`, `FromStrip(...)`) et `AnimationStateMachine` (`Add`, `AddTransition`, `SetDefault`, `GoTo`, `Update`, `CurrentState`, `CurrentFrame`, `IsFinished`).
* **`Animator`** : Pilote automatiquement le `SpriteRenderer` à partir d'un `PhysicsBody` sur le même objet :
  * `AnimationDefinition` : `Name`, `SizeX/Y`, `Row`, `StartCol`, `FrameCount`, `FrameDuration`, `Looping`.
  * `AnimationCondition` : `Always`, `VelocityXAbsGreaterThan`, `VelocityXAbsLessThan`, `VelocityYGreaterThan`, `VelocityYLessThan`.
  * `AnimationTransition` : `From`, `To`, `Condition`, `Threshold`.
  * `Apply()` reconstruit la machine d'états *(appelée dans `Start()` et via le bouton « Apply »)*.

---

## 4. Physique & Audio

### `Collider` *(détails dans [`physics.md`](physics.md))*

| Membre | Rôle |
| --- | --- |
| `ColliderShapeType Shape` | `Box` *(défaut)*, `Circle`, `Capsule`. |
| `float Width, Height` | Dimensions locales en **mètres** *(défaut `1 × 1`)* avant `WorldScale`. Cercle : diamètre `min(Width, Height)`. Capsule : verticale si `Height ≥ Width`. |
| `float OffsetX, OffsetY` | Décalage local en mètres *(suit la rotation de l'objet)*. |
| `string Tag` / `bool IsTrigger` | Identification et mode déclencheur sans résolution physique. |
| `WorldShape GetWorldShape()` / `Rectangle Bounds` | Forme transformée dans le monde et AABB englobant. |
| `float ComputeInertia(float mass)` | Moment d'inertie autour du centre du collider. |

> **Callbacks** : Surcharger `OnCollision(Collider)` ou `OnTriggerEnter(Collider)` dans un `Component` du même `GameObject`. Appelés à chaque frame de chevauchement *(sans normale ni point de contact)*.

### `PhysicsBody`

| Membre | Rôle |
| --- | --- |
| `Vector2 Velocity` | Vitesse linéaire en m/s. |
| `bool IsStatic` | Désactive l'intégration de vitesse et de gravité *(sols, murs)*. |
| `float GravityScale` / `float MaxFallSpeed` | Multiplicateur de gravité *(défaut `1`)* et vitesse de chute maximale en m/s. |
| `float Friction` / `float SurfaceFriction` | Amortissement horizontal *(défaut `0`, laisser à `0` pour rouler)* et friction de Coulomb *(défaut `0,4`, combinée $\sqrt{\mu_A \times \mu_B}$)*. |
| `float Mass` / `float Restitution` | Masse *(défaut `1`)* et rebond *(défaut `0` = aucun, `1` = élastique)*. |
| `bool FreezeRotation` | Défaut `true` *(verrouille la rotation)*. Décocher pour un corps rigide complet. |
| `float AngularVelocity` / `float AngularDrag` | Vitesse angulaire en °/s *(anti-horaire positif)* et amortissement *(défaut `0,05`)*. |
| `ApplyForce(Vector2)` / `ApplyImpulse(Vector2)` | Applique une force *(divisée par `Mass`)* ou une impulsion instantanée. |

> **⚠️ Points d'attention Physique**
> * **Murs statiques requis** : `CollisionSystem` ignore toute paire dont l'un des objets n'a pas de `PhysicsBody` — un mur fixe **doit** avoir un `PhysicsBody` avec `IsStatic = true`.
> * **Gravité & enfants** : `Physics.CalculatePhysics` multiplie la gravité (`-9.81`) par `Mass`, `IsGrounded` a été supprimé, et l'intégration écrit dans `transform.Position` *(local)*.

### `AudioSource`

* **Propriétés** : `ClipPath`, `Volume` (`0`–`1`), `Pitch` (`0.1`–`3`), `Loop`, `Spatial2D` *(position synchronisée sur `WorldPosition` chaque frame ; listener fixe à l'origine)*, `PlayOnStart`.
* **Contrôle** : `Play()`, `Stop()`, `Pause()`, `Resume()` *(boutons disponibles dans l'Inspector)* et `OnDestroy()` idempotent.

---

## 5. UI (`KoreEngine.UI`), Événements & Entrées

### Composants UI

* **`UICanvas`** : Définit la résolution de référence (`ReferenceWidth/Height = 1920×1080`) et calcule `ScaleX/Y` d'après `SceneManager.ViewportWidth/Height`. `Add<T>(element)` crée un `GameObject` enfant *(le canvas doit déjà être dans la scène)*.
* **`UIElement`** *(abstrait)* : `Rect` *(coordonnées de référence)*, `Visible`, `Canvas` et propriétés calculées `ScreenX/Y/Width/Height`.
* **`UIImage`** : Affiche une texture (`Texture`/`TexturePath`, `Filtering = Linear`).
* **`UIButton`** : Trois états visuels (`TextureNormal`, `TextureHover`, `TexturePressed`, repli sur `Normal`) et événement `KoreEvent OnClick` déclenché au clic gauche (`SDL.GetMouseState`) dans `ViewportMouse*`.

### `KoreEvent` & `PersistentListener` *(style `UnityEvent`)*

```csharp
public KoreEvent OnClick = new(); // Affiché et éditable dans l'Inspector

button.OnClick.AddListener(() => Console.WriteLine("Clic !"));
button.OnClick.Invoke();
```

* **`Listeners`** (`List<PersistentListener>`) : Édités dans l'Inspector et sérialisés (`TargetObject`, `ComponentType`, `MethodName`, `Argument`). Cible toute méthode publique d'instance `void` avec 0 ou 1 paramètre (`string`, `int`, `float`, `bool`), résolue par nom à chaque appel.
* **`AddListener(Action)` / `RemoveListener(Action)`** : Abonnés dynamiques par code *(non sérialisés)*, exécutés après les listeners persistants lors de `Invoke()`.

### `Input` *(statique)*

Gère les entrées clavier (`NewFrame`, `HandleEvent`, `GetKey`, `GetKeyDown`, `GetKeyUp`, `GetAnyKey`, `GetAnyKeyDown`, `KeyCode`).

> **⚠️ Comportement actuel d'`Input`**
> Les méthodes ne suivent pas encore la convention Unity :
> * `GetKey(k)` n'est vrai **que** durant la frame de réception d'un événement « touche enfoncée » *(et suit l'auto-répétition OS)*.
> * `GetKeyDown(k)` reste vrai **indéfiniment** après la première pression *(non vidé au relâchement)*.
> * `GetKeyUp(k)` reste toujours faux après la première pression.

---

## 6. Inspector, Prefabs & Utilitaires Runtime

### Types de champs Inspector (`InspectorField`)

Pour les composants ne surchargeant pas `GetInspectorFields()`, l'Inspector génère automatiquement les champs par réflexion (`float`, `int`, `byte`, `bool`, `string`, paires `XxxPath`/`Xxx`, `Vector2`, `Color`, `Rectangle`, enums, références `Component`/`GameObject` et `KoreEvent`).

| Champ personnalisé | Usage |
| --- | --- |
| `TextField` / `ButtonField` | Texte en lecture seule (`Func<string>`) ou bouton d'action (`Action`, `Tooltip`). |
| `FloatField` / `IntField` | Champ numérique ou `Slider` avec `Min`/`Max` et vitesse `Value`. |
| `BoolField` / `StringField` / `EnumField` | Case à cocher, champ texte (`MaxLength = 64`) ou liste déroulante (`Names`). |
| `TextureField` / `AudioClipField` | Sélecteurs de ressources scannant `Assets/` et `Packages/`. |
| `ComponentRefField` / `GameObjectField` | Sélecteurs de références dans la scène. |
| `KoreEventField` / `ListField` | Éditeur de listeners `KoreEvent` et listes dynamiques *(utilisé par `Animator`)*. |

### Instanciation, Prefabs & Réglages

* **`GameObject.Instantiate(Scene, Vector2? position = null)`** : Clone l'objet, ses enfants, ses composants et ses `KoreEvent` par sérialisation *(les références pointant hors de la hiérarchie clonée sont omises)*.
* **`PrefabManager`** *(statique)* : `PrefabFiles()` *(liste des `.kprefab` sous `Assets/`)*, `Save(obj, path)` et `Instantiate(path, scene, parent?, position?)`.
* **`ProjectSettings`** *(statique)* : `StartupScene`, `Load()` et `Save()` sur `Assets/ProjectSettings.txt`.

### Types de base

* **`Vector2`** *(struct `float`)* : Opérateurs `+ − * /`, constantes (`Zero`, `One`, `NegativeOne`, `Up (0,1)`, `Down (0,-1)`, `Left`, `Right`), `Length`, `LengthSquared`, `Normalize`, `Distance`, `DistanceSquared`, `Dot`, `Cross`, `Lerp`, `LerpUnclamped`.
* **`Rectangle`** *(struct `float`, mètres)* : `X, Y, Width, Height`, `Left/Right/Top/Bottom`, `Intersects(other)`.
* **`Color`** *(classe)* : `R, G, B` (`int`), constantes `Black`, `White`, `Red`, `Green`, `Blue` *(sans canal alpha)*.
* **`Logger`** *(statique)* : `Log`, `Warning`, `Error(message, file?, line?)`, `Sucess` *(sic)*, `Clear`, `Entries`, `OnLog` *(niveaux : `Info`, `Warning`, `Error`, `Sucess`)*.