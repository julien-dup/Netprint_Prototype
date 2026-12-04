# Connexion Entra ID (OIDC / OAuth 2) pour NetPrint.Web et le serveur MCP — conception

**Date** : 04/12/2026 — **Statut** : étude, à valider par David — **Branche** : `noyau/etude-connexion-entra`
**Dépôts concernés** : `Netprint_Prototype` (NetPrint.Web, Noyau, Socle) et `D:\dvp\mcp-netprint` (serveur MCP PHP sur IBM i).

## 1. Intention

Chaque utilisateur du bureau a un compte Microsoft 365. On veut :

- **dans NetPrint.Web**, se connecter avec ce compte (Entra ID) au lieu du profil et du mot de passe IBM i, sans
  ressaisie si l'utilisateur est déjà connecté à Microsoft (SSO) ;
- **dans le serveur MCP**, que chaque appel soit celui d'une personne identifiée, avec des droits précis : telles sociétés
  (8 oui, 31 non), telles familles d'outils (chiffre d'affaires oui, devis non). Aujourd'hui le MCP n'a qu'un jeton
  partagé par instance (`MCP_TOKEN`) et un périmètre de sociétés fixé au lancement (`MCP_PERIMETRE`).

Dans les deux cas, l'identité Entra (**tenantId + objectId**) mène à un **profil NetPrint**, et ce sont les droits
NetPrint de ce profil qui s'appliquent : AI00F (profil déclaré), PRT000P1 `STEssss` (société), PRT000P1 par programme.

## 2. Objectifs, non-objectifs, anti-objectifs

**Objectifs**
- Connexion du bureau par Entra ID (OIDC), SSO, plusieurs organisations Microsoft (une par client du SaaS).
- Correspondance (tenantId, objectId, société) → profil NetPrint, **un profil possible par société** (le cas existe).
- Serveur MCP : vérification du jeton Entra **par le serveur PHP lui-même** (décision de David : un site peut n'avoir
  que le MCP, sans NetPrint.Web joignable), puis droits du profil par société et par famille d'outils.
- Écran d'administration des correspondances dans NetPrint.Web.

**Non-objectifs**
- Les tablettes de l'atelier (magasiniers, sans compte Entra) : leur connexion actuelle (profil IBM i + mot de passe,
  session restreinte au module des sorties de fabrication, `EndpointsAtelier` / `PosteAtelier`) **ne change pas**.
  Évolution possible plus tard : inscription de la tablette par code administrateur + code opérateur court.
- Pas de nouveau modèle de droits : PRT000P1 reste la seule source des droits (sociétés, programmes, familles MCP).
- Pas de connexion des requêtes DB2 au nom de l'utilisateur : les deux applications gardent leur compte de service.
- Pas de passage des jetons du MCP par NetPrint.Web (écarté, § 4.2).

**Anti-objectifs** (ce qui ferait échouer l'étude même si « ça marche »)
- Un utilisateur Entra d'une organisation non autorisée, ou non rattaché, qui accède à quoi que ce soit.
- Un outil MCP qui écrit (`dupliquer_devis`, `deposer_commande`…) appelé sans droit d'écriture du profil.
- Un MCP qui ouvre plus que son périmètre d'instance : les droits de l'utilisateur ne font que réduire `MCP_PERIMETRE`.
- Des droits gérés à deux endroits (Entra + PRT000P1) qui divergent.

## 3. Contraintes

- Règles du dépôt (CLAUDE.md) : Module → Noyau → Socle, SQL paramétré dans `Donnees/`, société lue dans la session,
  charte d'interface (rien chargé à l'ouverture, grille `class="grille"` exportable, pas d'`alert`/`confirm`,
  adresses protégées).
- DB2 NP11F de test partagé : nouvelles tables par script daté ; tables à journaliser si écrites en transaction.
- Serveur MCP : PHP 8 en PASE, `php-mcp/server` 3.0.2 **déjà modifié localement** dans `vendor/` (contrôle du jeton dans
  `StreamableHttpServerTransport`, l. 174-182), mode `stateless`, aucune bibliothèque JWT installée aujourd'hui.
- Entra : jetons d'accès v2 (`accessTokenAcceptedVersion = 2`), émetteur propre à chaque organisation
  (`https://login.microsoftonline.com/{tid}/v2.0`), consentement de l'administrateur de chaque organisation cliente.

## 4. Approches

### 4.1 Comment la correspondance est remplie — **choix ouvert**

| | Principe | Pour | Contre |
|---|---|---|---|
| **A. Liaison par l'utilisateur** *(recommandée)* | Première connexion Entra sans correspondance : NetPrint demande **une fois** profil + mot de passe IBM i + société, les vérifie comme aujourd'hui (`VerifierConnexionAsync`) et enregistre la ligne. | Aucune saisie d'identifiant Entra par un administrateur ; preuve que la personne détient le profil. | Un site « MCP seul » n'a pas d'écran pour lier : liaison faite depuis une instance web, ou par l'administrateur (B). |
| **B. Liaison par l'administrateur** | L'écran d'administration recherche l'utilisateur dans l'annuaire Microsoft (Graph) et lui affecte un profil. | Contrôle total, rien à faire pour l'utilisateur. | Droit de lecture de l'annuaire (`User.Read.All`) à faire consentir par chaque organisation ; tout est saisi à la main. |
| C. Profil stocké dans Entra (attribut, comme `info` de MenuNetprint) | Le profil arrive dans le jeton. | Pas de table. | Plus de correspondance tenantId + objectId, droits gérés en partie hors de NetPrint. **Écartée.** |

David n'a pas encore tranché entre A et B. La conception ci-dessous **permet les deux** : même table, même écran ;
A ajoute la page « Lier mon compte », B ajoute la recherche dans l'annuaire. Recommandation : **A, plus l'ajout manuel
par l'administrateur** (saisie de l'objectId copié du portail Entra) pour les sites sans écran — ce qui évite le droit
`User.Read.All`. B pourra s'ajouter ensuite sans rien changer d'autre.

### 4.2 Qui vérifie le jeton du MCP — **décidé : le serveur PHP**

- Retenu : Claude (Desktop ou claude.ai) obtient un jeton d'accès Entra destiné au MCP ; le PHP le vérifie (signature
  par les clés publiées par Entra, émetteur, destinataire, expiration) et lit lui-même correspondance et droits dans DB2.
- Écarté : NetPrint.Web en serveur d'autorisation qui délivre ses propres jetons au MCP — un site peut ne pas avoir
  de NetPrint.Web.

### 4.3 Protocoles

- **NetPrint.Web : OIDC** (flux « authorization code » + PKCE, bibliothèque Microsoft.Identity.Web). Le jeton d'identité
  donne `tid` et `oid` ; NetPrint garde ensuite **son propre cookie** de session (`SessionNetPrint`), comme aujourd'hui.
- **MCP : OAuth 2 seul** (norme d'autorisation MCP) : le serveur est une « ressource protégée » ; il n'a besoin que du
  jeton d'accès, qui contient aussi `tid` et `oid`.

## 5. Conception

### 5.1 Données (NP11F, script daté)

**Organisations autorisées** — table `PRTENTT` (nom à confirmer au moment du script) :

| Colonne | Rôle |
|---|---|
| `ETID` CHAR(36) | tenantId (clé) |
| `ENOM` VARCHAR(80) | nom affiché (ex. « Printor ») |
| `EACTIF` CHAR(1) | `O` / `N` |

**Correspondances** — table `PRTENTU` :

| Colonne | Rôle |
|---|---|
| `ETID` CHAR(36), `EOID` CHAR(36) | identité Entra |
| `RSOC` DEC(4,0) | société ; **0 = toutes les autres sociétés** |
| `RPRF` CHAR(10) | profil NetPrint (AI00F) |
| `ENOMU` VARCHAR(120) | nom / adresse de l'utilisateur au moment de la liaison (affichage seulement, jamais une clé) |
| `ECREE`, `ECREEP` | date-heure et auteur de la liaison (profil, ou `LIAISON` pour l'approche A) |
| `EUTIL` | dernière utilisation (web ou MCP) |

- Clé unique (`ETID`, `EOID`, `RSOC`) : **une société mène à un seul profil**. C'est ce qui permet au MCP de trancher
  sans rien demander.
- Résolution du profil pour une société S : ligne `RSOC = S`, sinon ligne `RSOC = 0`, sinon aucun accès. Puis contrôles
  habituels sur ce profil : AI00F, `STEssss` (pas `**`), programmes.

### 5.2 Familles d'outils MCP dans PRT000P1

Des « programmes » PRT000P1 dédiés au MCP, réglés comme les autres (profil, sinon groupe AI00F) :

| Programme (APGM) | Outils | Option contrôlée |
|---|---|---|
| `MCPCA` | `chiffre_affaires_mensuel_multi_criteres`, `lister_valeurs_distinctes_dimension`, `rechercher_valeur_dans_dimensions` | Total |
| `MCPDEVIS` | recherche / comptage / similaires / fiches / fourchettes devis et étuis | Total ; `dupliquer_devis` et `revaloriser_devis` : + Création / Modification |
| `MCPCDE` | `verifier_commande`, `deposer_commande`, `chiffrer_commande_attente`… | Total ; dépôt et chiffrage : + Création / Modification |
| `MCPFACADE` | `lister_entites`, `decrire_entite`, `interroger_entite` | Total |
| `MCPPROD`, `MCPACHAT`, `MCPCLIENT` | outils de production, achats, clients (selon les fichiers `*Elements.php`) | Total |

La table outil → famille → option est **un seul fichier PHP** ; un outil absent de cette table est **refusé**.
`lister_societes` ne renvoie que les sociétés auxquelles l'utilisateur a accès.

**Point ouvert (D1)** : dans PRT000P1, *aucune ligne = tout est permis*. Un utilisateur nouvellement lié aurait donc tous
les outils MCP. Proposition : exiger en plus un droit d'accès MCP explicite — programme `MCPACCES` dont l'option
Visualisation doit être **autorisée par une ligne existante** (sans ligne = refus), exception à la règle générale
limitée au MCP. À valider.

### 5.3 NetPrint.Web

- **Inscription Entra** « NetPrint » ouverte à plusieurs organisations ; adresse de retour de chaque instance.
  Configuration : `Entra:ClientId`, secret ou certificat en user-secrets / variable d'environnement (jamais dans le dépôt).
- **Mode de connexion** (`Authentification:Mode` = `IbmI` | `Entra` | `Mixte`) : permet de basculer instance par
  instance. En `Entra`, la page `/connexion` du bureau redirige d'elle-même vers Microsoft (SSO : aucune saisie si la
  session Microsoft existe) ; `/connexion?local` garde le formulaire profil + mot de passe pour le dépannage, **seulement
  en `Mixte`**. Le mode démo reste réservé au développement. La connexion de l'atelier ne change pas.
- **Retour de Microsoft** (schéma OIDC temporaire, puis cookie NetPrint) :
  1. organisation absente ou inactive dans `PRTENTT` → refus, message ;
  2. aucune correspondance → page « Lier mon compte » (approche A) ou message « demandez à votre administrateur » (B) ;
  3. sinon choix de la société : sociétés des lignes `RSOC ≠ 0`, plus celles autorisées (`STEssss`) au profil de la ligne
     `RSOC = 0`. Préremplie avec la dernière société utilisée. Contrôles de `VerifierConnexionAsync` **sans le mot de passe**
     (à découper : vérification du mot de passe d'un côté, AI00F + société de l'autre) ;
  4. `SessionNetPrint.OuvrirAsync` avec en plus les claims `tid` et `oid`.
- **Changement de société** (`/compte/parametres`) : le profil peut changer avec la société (résolution § 5.1).
- **Révocation** : à chaque validation du cookie, au plus tous les 15 minutes (`OnValidatePrincipal`), on vérifie que
  la correspondance existe toujours et que l'organisation est active ; sinon déconnexion. (Un compte désactivé dans
  Entra n'est pas vu par NetPrint avant la fin de sa session : accepté, la suppression de la liaison coupe l'accès.)
- **Lier un autre profil** : depuis Paramètres, même page qu'en A, pour ajouter une ligne pour une autre société.

### 5.4 Serveur MCP (PHP)

- **Inscription Entra** « NetPrint MCP » ouverte à plusieurs organisations, exposant une autorisation `mcp.acces` ;
  `accessTokenAcceptedVersion = 2`. Le client Claude y est déclaré à l'avance (identifiant client + secret saisis dans
  les réglages avancés du connecteur ; adresse de retour de claude.ai).
- **Métadonnées de ressource protégée** (RFC 9728) : `GET /.well-known/oauth-protected-resource` indique Entra comme
  serveur d'autorisation et l'autorisation attendue ; une requête sans jeton reçoit `401` avec l'en-tête
  `WWW-Authenticate: Bearer resource_metadata="…"`. À ajouter dans le transport (déjà modifié dans `vendor/`) ou, mieux,
  dans un intercepteur propre au projet.
- **Vérification du jeton** : signature RS256 avec les clés Entra (mises en cache, rechargées si une clé est inconnue),
  `iss` = `https://login.microsoftonline.com/{tid}/v2.0` avec le `tid` du jeton, `tid` présent et actif dans `PRTENTT`,
  `aud` = identifiant de l'inscription MCP, `exp` / `nbf`, `scp` contient `mcp.acces`.
- **Variables** : `MCP_AUTH` = `entra` | `token` (actuel) | vide (aucun contrôle, dev) ; `MCP_ENTRA_CLIENT_ID`. Défaut =
  comportement actuel (rétrocompatible, comme `MCP_TOKEN`).
- **Droits, à chaque appel d'outil**, en un seul point (avant l'appel du handler, pas dans chaque outil) :
  société de l'appel (paramètre `societe`, sinon déduite de la boîte mail, sinon défaut de l'instance) → dans le
  périmètre de l'instance → profil (§ 5.1) → AI00F → `STEssss` → `MCPACCES` (D1) → famille de l'outil → option
  d'écriture si besoin. Un refus renvoie une erreur MCP lisible (« Vous n'avez pas accès au chiffre d'affaires de la
  société 31 »), sans dire si la société existe (comme `SOCIETE_INCONNUE` aujourd'hui).
- **Identité de l'appel jusqu'au handler** : `php-mcp/server` 3.0.2 n'a pas d'objet de contexte par requête. En mode
  `stateless`, l'identité est posée par l'intercepteur dans un porteur propre à la requête et lue par le contrôle des
  droits ; le builder vérifie que le traitement d'une requête ne peut pas s'entrelacer avec une autre (boucle ReactPHP).
- **Cache** des droits et correspondances : 5 minutes en mémoire (le serveur tourne longtemps).
- **Journal** : une ligne par appel (profil, tid/oid, outil, société, accepté / refusé).

### 5.5 Écran d'administration (NetPrint.Web, Noyau)

- **Accès** : programme PRT000P1 `PRTENTRA` (Total / Création / Suppression), sinon administrateurs AI00F (`ACUT3`).
- **Onglet Correspondances** : critères (organisation, profil, nom, société) puis bouton Rechercher — rien chargé à
  l'ouverture. Grille exportable : organisation, nom de l'utilisateur, objectId, société (« Toutes » pour 0), profil,
  liée le / par, dernière utilisation. Actions : **ajouter** (organisation, objectId collé depuis le portail Entra, nom,
  société, profil — profil vérifié dans AI00F), **modifier le profil ou la société**, **supprimer** (confirmation dans
  l'écran, pas de `confirm`).
- **Onglet Organisations** : liste de `PRTENTT`, ajout, activation / désactivation (désactiver coupe tout le monde de
  l'organisation, web et MCP).
- **Vue « Droits résultants »** d'une ligne (lecture seule) : sociétés accessibles et familles MCP autorisées, calculées
  avec les mêmes règles que le serveur PHP — pour répondre à « pourquoi n'ai-je pas accès ? ».
- Approche B (si retenue plus tard) : bouton « Chercher dans l'annuaire » à la place de la saisie de l'objectId.
- Parcours Playwright dans `tests/NetPrint.Parcours`, comme pour tout écran.

### 5.6 Découpage proposé

1. **Essai de faisabilité MCP** (jetable) : inscription Entra de test, connecteur claude.ai avec identifiant client
   déclaré, jeton reçu et vérifié par un petit script PHP en PASE (présence d'OpenSSL, bibliothèque JWT installable par
   Composer). Point de risque à lever d'abord : Entra v2 refuse le paramètre `resource` (RFC 8707) que les clients MCP
   envoient — à vérifier avec le client Claude réel.
2. Tables + écran d'administration (Noyau / Web).
3. Connexion Entra de NetPrint.Web (mode `Mixte` d'abord).
4. Serveur MCP : vérification Entra, droits par appel, journal (dépôt `mcp-netprint`, sa propre branche et sa spec).

## 6. Décisions

| Sujet | Décision | Par |
|---|---|---|
| Fournisseur | Entra ID, un compte Microsoft 365 par utilisateur du bureau, SSO | David |
| Clé de correspondance | tenantId + objectId (+ société) → profil | David (société : proposition validée dans l'échange) |
| Vérification du jeton MCP | par le serveur PHP lui-même | David |
| Droits MCP | par société et par famille d'outils, gérés dans PRT000P1 | David (familles en pseudo-programmes : proposition) |
| Tablettes de l'atelier | connexion actuelle inchangée | proposition |
| Remplissage de la correspondance | A ou B — **ouvert** (recommandation : A + ajout manuel) | à trancher |

## 7. Points ouverts

- **D1** — accès MCP explicite (`MCPACCES`) ou règle PRT000P1 habituelle (sans ligne = permis).
- **D2** — A ou B (§ 4.1).
- Noms définitifs des tables et des programmes PRT000P1 (vérifier qu'ils ne sont pas déjà pris dans `carto_tables.csv`).

## 8. Laissé au builder

Nommage des classes, emplacement exact (Socle pour l'OIDC et la session, Noyau pour la correspondance et l'écran),
bibliothèque JWT PHP, forme du porteur d'identité PHP, textes des messages, durée exacte du cache.
