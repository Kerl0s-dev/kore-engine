# KoreEngine — Physique, unités et collisions

> Mise à jour du **26/10/2026** — unités en **mètres**, formes de collider (`Box`, `Circle`, `Capsule`), rotation physique (`PhysicsBody`) et pipeline hybride **Swept AABB / SAT**.

## 1. Unités et conventions

| Grandeur | Unité / Sens | Détails et pièges |
| --- | --- | --- |
| Positions, tailles de collider, `SpriteRenderer.Size` | **Mètres** | `Camera.Position` est aussi en mètres. |
| `FrameSize`, `Camera.ViewWidth/Height`, UI | **Pixels** | Taille d'une frame de spritesheet, vue caméra et UI. |
| Vitesses (`Velocity`, `MaxFallSpeed`) | **m/s** | `PhysicsBody.Velocity` et limite de chute. |
| Gravité (`Physics.gravity`) | **$-9,81\text{ m/s}^2$** | Axe **Y vers le haut**. |
| Rotation (`Transform.Rotation`, `WorldRotation`) | **Degrés** (anti-horaire +) | Sens positif anti-horaire, comme Unity. |
| `AngularVelocity` / `AngularDrag` | **°/s** / **1/s** | Résolveur en rad/s en interne ; $\text{AngularVelocity} /= 1 + \text{AngularDrag} \times dt$. |

* **Mètres $\leftrightarrow$ pixels** : `Renderer.PixelsPerUnit` (défaut `100`) $\times$ `Camera.Zoom` ($1\text{ m} = 100\text{ px}$ à `Zoom = 1`), avec conversion **Y-haut (monde) $\leftrightarrow$ Y-bas (écran)** uniquement dans `Camera.WorldToScreen` / `ScreenToWorld`.
* **Rendu et rotation** : SDL tourne en sens horaire à l'écran ; `SpriteRenderer` transmet donc **`-WorldRotation`** à `Renderer` pour rester aligné avec la physique.
* **`Rectangle`** : struct de `float` en mètres où `Y` correspond au bord **bas** et `Bottom = Y + Height` au bord **haut** en espace monde.

## 2. `Collider` et formes

| Membre | Rôle |
| --- | --- |
| `ColliderShapeType Shape` | `Box` (défaut), `Circle` ou `Capsule`. |
| `float Width, Height` | Dimensions locales en **mètres** (défaut $1 \times 1$) avant `WorldScale`. |
| `float OffsetX, OffsetY` | Décalage en mètres dans le repère local, **suivant la rotation** du `Transform`. |
| `string Tag`, `bool IsTrigger` | Un *trigger* détecte le chevauchement sans résoudre de collision. |
| `WorldShape GetWorldShape()` | Retourne la forme en espace monde (position, rotation, échelle). |
| `Rectangle Bounds` | **AABB englobant** la forme (phase large et sélection éditeur). |
| `float ComputeInertia(float mass)` | Calcule le moment d'inertie autour du centre du collider. |

Géométrie des formes (après application de l'échelle, sans support de l'échelle non uniforme combinée à une rotation) :

* **`Box`** : rectangle $\text{Width} \times \text{Height}$ (OBB lorsqu'il est tourné).
* **`Circle`** : diamètre égal à $\min(\text{Width}, \text{Height})$.
* **`Capsule`** : boîte $\text{Width} \times \text{Height}$ — **verticale** si $\text{Height} \ge \text{Width}$ (rayon $\text{Width} / 2$), sinon **horizontale** (rayon $\text{Height} / 2$).

> **Callbacks** : `OnCollision(Collider other)` et `OnTriggerEnter(Collider other)` sont virtuels sur `Component` et relayés par le `Collider` aux autres composants du même `GameObject` à **chaque frame** de contact/chevauchement, sans normale ni point de contact.

## 3. `PhysicsBody`

| Membre | Comportement |
| --- | --- |
| `Vector2 Velocity` | Vitesse linéaire en m/s. |
| `bool IsStatic` | Désactive vitesse et gravité (masse infinie dans le solveur). |
| `float GravityScale` | Multiplicateur de gravité (défaut `1`). |
| `float Friction` | Amortissement exponentiel de `Velocity.X` (défaut `0`) — **laisser à `0`** sur un corps qui roule. |
| `float SurfaceFriction` | Friction de Coulomb (défaut `0,4`), combinée au contact via $\mu = \sqrt{\mu_A \times \mu_B}$. |
| `float Mass` | Masse du corps (défaut `1`). |
| `float Restitution` | Rebond de `0` (aucun) à `1` (parfait), défaut `0` ; valeur max des deux corps au contact. |
| `float MaxFallSpeed` | Plafond de vitesse de chute en m/s. |
| `bool FreezeRotation` | `true` par défaut (bloque la rotation physique) ; mettre à `false` pour un corps rigide rotatif. |
| `float AngularVelocity` / `AngularDrag` | Vitesse angulaire (°/s, anti-horaire +) et amortissement angulaire (défaut `0,05`). |
| `ApplyForce(Vector2)` / `ApplyImpulse(Vector2)` | Applique une force (divisée par `Mass`) ou une impulsion. |

* **Ordre par frame** : `PhysicsBody.Update(dt)` lance `Physics.CalculatePhysics` (gravité et friction), applique `MaxFallSpeed`, met à jour $\text{transform.Position} += \text{Velocity} \times dt$, puis, si `FreezeRotation` est faux, applique `AngularDrag` et fait tourner autour du centre de masse (ajustant `transform.Position` si l'offset n'est pas nul).
* **`IsGrounded` supprimé** : il n'existe actuellement aucune API dédiée pour tester si un corps touche le sol.

## 4. Pipeline de collision et limites connues

Dans `Scene.Update`, l'ordre est : **composants hors `PhysicsBody`** $\rightarrow$ **`PhysicsBody`** $\rightarrow$ **`CollisionSystem.Update`** (paires en $O(n^2)$). **Les deux objets d'une paire doivent posséder un `PhysicsBody`** (deux corps statiques sont ignorés).

### Choix du solveur

* **Swept AABB** (continu) : utilisé pour **deux boîtes alignées sur les axes** (rotations multiples de 90°) sans corps dynamique ayant `FreezeRotation = false`.
* **SAT** (discret) : utilisé dès qu'il y a une forme tournée, un cercle, une capsule ou un corps dynamique rotatif (`FreezeRotation = false`).

### Déroulement du chemin SAT

1. **Détection (`ShapeCollision.Test`)** : noyaux convexes (point, segment, rectangle) épaissis d'un rayon ; test des normales d'arêtes et des axes sommet $\rightarrow$ point le plus proche pour les formes arrondies, retournant normale et profondeur minimale.
2. **Manifold (`ContactManifold`)** : produit 1 ou 2 points de contact (clipping d'arête incidente si une boîte a une face parallèle à la normale, sinon point entre les points les plus proches).
3. **Correction de position** : repousse le corps dynamique (ou répartit selon la masse entre deux corps dynamiques).
4. **Impulsions (`ContactSolver` / `RigidBodyBridge`)** : 10 itérations séquentielles sans *warm starting*, avec impulsion normale (restitution active si la vitesse d'impact dépasse $1\text{ m/s}$) et friction bornée par $\mu \times \text{impulsion normale}$, mettant à jour `Velocity` et `AngularVelocity`.
5. **Triggers** : détectés sans résolution physique.

### Inertie et limites connues

* **Inertie (`ComputeInertia`)** : boîte $\frac{m(w^2 + h^2)}{12}$, cercle $\frac{m r^2}{2}$, capsule via rectangle central + deux demi-disques ; inertie infinie si statique ou `FreezeRotation = true`.
* **Pas d'anti-tunneling en SAT** : un déplacement rapide sur une frame peut traverser un collider fin.
* **Pénétrations profondes et empilements** : points de contact précis surtout pour de faibles pénétrations (~10 cm pour 1 m) ; absence de *warm starting* pouvant provoquer des vibrations sur des piles ou un point unique entre deux capsules parallèles.
* **Gravité $\times$ masse** : `Physics.CalculatePhysics` multiplie la gravité par `Mass`, faisant tomber les corps plus lourds plus vite.
* **Objets enfants** : l'intégration et la collision écrivent dans `transform.Position` (local) et supposent des objets racines pour la rotation physique.
* **Swept AABB** : sans point de contact ni rotation, d'où le basculement vers SAT dès qu'une rotation est impliquée.