# Connexion Entra ID (OIDC / OAuth 2) pour NetPrint.Web et le serveur MCP — conception

**Date** : 04/12/2026 — **Statut** : validée par David le 04/12 (plan : `docs/superpowers/plans/2026-12-04-connexion-entra-id.md`) — **Branche** : `noyau/etude-connexion-entra`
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
- Clients du MCP visés : Claude (Desktop, claude.ai) et Microsoft Copilot (agents Copilot Studio).

**Contexte de déploiement (David, 04/12)** : chaque client a **son propre serveur** et ses sociétés, sans mélange ;
une instance NetPrint.Web / MCP ne sert donc qu'une organisation cliente (plus l'organisation Axilog pour le support).
Seule la base de test NP11F contient des sociétés de groupes concurrents : là, `MCP_PERIMETRE` reste le cloisonnement.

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

### 4.1 Comment la correspondance est remplie — **décidé : B (David, 04/12)**

| | Principe | Pour | Contre |
|---|---|---|---|
| A. Liaison par l'utilisateur | Première connexion Entra sans correspondance : NetPrint demande **une fois** profil + mot de passe IBM i + société, les vérifie comme aujourd'hui (`VerifierConnexionAsync`) et enregistre la ligne. | Aucune saisie d'identifiant Entra par un administrateur ; preuve que la personne détient le profil. | Un site « MCP seul » n'a pas d'écran pour lier : liaison faite depuis une instance web, ou par l'administrateur (B). |
| **B. Liaison par l'administrateur** *(retenue)* | L'écran d'administration recherche l'utilisateur dans l'annuaire Microsoft (Graph) et lui affecte un profil. | Contrôle total, rien à faire pour l'utilisateur, aucun mot de passe IBM i. | Lecture de l'annuaire à autoriser ; chaque liaison est faite par l'administrateur. |
| C. Profil stocké dans Entra (attribut, comme `info` de MenuNetprint) | Le profil arrive dans le jeton. | Pas de table. | Plus de correspondance tenantId + objectId, droits gérés en partie hors de NetPrint. **Écartée.** |

**B retenue** (David, 04/12) : si Entra autorise l'accès et qu'une correspondance existe, le mot de passe du profil
IBM i est inutile — les applications travaillent avec un compte de service. A est écartée : elle reposait sur ce mot de
passe. Les profils du bureau n'ont donc plus besoin de mot de passe IBM i pour NetPrint.Web (ils en gardent un tant que
le 5250 / WinDev l'exigent).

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
| `ECREE`, `ECREEP` | date-heure et auteur de la liaison (profil de l'administrateur) |
| `EUTIL` | dernière utilisation (web ou MCP) |

- Clé unique (`ETID`, `EOID`, `RSOC`) : **une société mène à un seul profil**. C'est ce qui permet au MCP de trancher
  sans rien demander.
- Résolution du profil pour une société S : ligne `RSOC = S`, sinon ligne `RSOC = 0`, sinon aucun accès. Puis contrôles
  habituels sur ce profil : AI00F, `STEssss` (pas `**`), programmes.

### 5.2 Familles d'outils MCP dans PRT000P1

Des « programmes » PRT000P1 dédiés au MCP, lus comme les autres (ligne du profil, sinon de son groupe AI00F), mais avec
**refus par défaut** (décision de David, 04/12) : pour un programme `MCP*`, **aucune ligne = refusé** ; une ligne
existante autorise ce qui n'est pas `**`. Cela vaut en lecture (option Total) comme en écriture (Création,
Modification). Les lignes des utilisateurs du MCP sont donc à créer avant la mise en service (l'écran du § 5.5 les
montre).

| Programme (APGM) | Outils | Option contrôlée |
|---|---|---|
| `MCPCA` | `chiffre_affaires_mensuel_multi_criteres`, `lister_valeurs_distinctes_dimension`, `rechercher_valeur_dans_dimensions` | Total |
| `MCPDEVIS` | recherche / comptage / similaires / fiches / fourchettes devis et étuis | Total ; `dupliquer_devis` et `revaloriser_devis` : + Création / Modification |
| `MCPCDE` | `verifier_commande`, `deposer_commande`, `chiffrer_commande_attente`… | Total ; dépôt et chiffrage : + Création / Modification |
| `MCPFACADE` | `lister_entites`, `decrire_entite`, `interroger_entite` | Total |
| `MCPPROD`, `MCPACHAT`, `MCPCLIENT` | outils de production, achats, clients (selon les fichiers `*Elements.php`) | Total |

La table outil → famille → option est **un seul fichier PHP** ; un outil absent de cette table est **refusé**.
`lister_societes` ne renvoie que les sociétés auxquelles l'utilisateur a accès.

Le droit sur la société (`STEssss`) garde la règle habituelle (sans ligne = permis) : il est le même que dans le web,
et le refus par défaut des familles suffit à fermer le MCP à un utilisateur à qui rien n'a été accordé.

> **Mise à jour du 08/12/2026 (David)** : les lignes `MCP*` ne seront pas créées dans PRT000P1 ; les droits MCP attendent le nouveau modèle de droits « Administration » (projet à part, bascule d'un seul coup). Le tableau ci-dessus décrit l'intention d'origine ; l'écran d'administration affiche en attendant les familles « Refusé (aucune ligne) ».

### 5.2 bis Inscriptions Entra : deux par client, chez Axilog (David, 04/12)

- Les inscriptions d'applications sont créées **dans l'organisation Axilog** (éditeur), jamais chez le client, et
  **deux par client** : « NetPrint – <client> » (web) et « NetPrint MCP – <client> » (API `mcp.acces`), plus une paire
  « (essai) » pour le développement.
- Raisons : chaque serveur client a **son propre certificat** (un serveur compromis ne force pas à changer le certificat
  de tous les clients) ; chaque inscription web ne connaît que l'adresse de retour de **son** serveur ; chaque serveur MCP
  a son propre destinataire (`aud`), donc un jeton obtenu pour le MCP d'un client est refusé par celui d'un autre.
- Elles restent ouvertes à plusieurs organisations (« multilocataire ») : c'est ce qui permet aux utilisateurs du client
  (son organisation) **et** au support Axilog (organisation Axilog) de se connecter, chacun filtré par `PRTENTT`.
- **Mise en service d'un client**, une fois : (1) Axilog crée les deux inscriptions et le certificat du serveur web ;
  (2) l'administrateur Microsoft du client donne son consentement par le lien
  `https://login.microsoftonline.com/<tenant du client>/adminconsent?client_id=<ID de l'application>` (pour chacune des
  deux), ce qui les ajoute à ses « Applications d'entreprise » où il choisit qui y accède et ajoute sa règle de double
  authentification ; (3) son organisation est ajoutée dans `PRTENTT` ; (4) son administrateur NetPrint crée les
  correspondances. Procédure détaillée dans le guide technique (plan, tâche 9).

### 5.3 NetPrint.Web

- **Inscription Entra** « NetPrint – <client> » (§ 5.2 bis) ; adresse de retour du serveur du client.
  Configuration : `Entra:ClientId`, secret ou certificat en user-secrets / variable d'environnement (jamais dans le dépôt).
- **Mode de connexion** (`Authentification:Mode` = `IbmI` | `Entra` | `Mixte`) : permet de basculer instance par
  instance. En `Entra`, la page `/connexion` du bureau redirige d'elle-même vers Microsoft (SSO : aucune saisie si la
  session Microsoft existe) ; `/connexion?local` garde le formulaire profil + mot de passe pour le dépannage, **seulement
  en `Mixte`**. Le mode démo reste réservé au développement. La connexion de l'atelier ne change pas.
- **Retour de Microsoft** (schéma OIDC temporaire, puis cookie NetPrint) :
  1. organisation absente ou inactive dans `PRTENTT` → refus, message ;
  2. aucune correspondance → message « Votre compte Microsoft n'est rattaché à aucun profil NetPrint : demandez-le à
     votre administrateur », avec le nom et l'objectId affichés pour qu'il les transmette ;
  3. sinon choix de la société : sociétés des lignes `RSOC ≠ 0`, plus celles autorisées (`STEssss`) au profil de la ligne
     `RSOC = 0`. Préremplie avec la dernière société utilisée. Contrôles de `VerifierConnexionAsync` **sans le mot de passe**
     (à découper : vérification du mot de passe d'un côté, AI00F + société de l'autre) ;
  4. `SessionNetPrint.OuvrirAsync` avec en plus les claims `tid` et `oid`.
- **Changement de société** (`/compte/parametres`) : le profil peut changer avec la société (résolution § 5.1).
- **Révocation** : à chaque validation du cookie, au plus tous les 15 minutes (`OnValidatePrincipal`), on vérifie que
  la correspondance existe toujours et que l'organisation est active ; sinon déconnexion. (Un compte désactivé dans
  Entra n'est pas vu par NetPrint avant la fin de sa session : accepté, la suppression de la liaison coupe l'accès.)

### 5.4 Serveur MCP (PHP)

- **Inscription Entra** « NetPrint MCP – <client> » (§ 5.2 bis), exposant une autorisation `mcp.acces` ;
  `accessTokenAcceptedVersion = 2`. Le client Claude y est déclaré à l'avance (identifiant client + secret saisis dans
  les réglages avancés du connecteur ; adresse de retour de claude.ai).
- **Métadonnées de ressource protégée** (RFC 9728) : `GET /.well-known/oauth-protected-resource` indique Entra comme
  serveur d'autorisation et l'autorisation attendue ; une requête sans jeton reçoit `401` avec l'en-tête
  `WWW-Authenticate: Bearer resource_metadata="…"`. À ajouter dans le transport (déjà modifié dans `vendor/`) ou, mieux,
  dans un intercepteur propre au projet.
- **Vérification du jeton** : signature RS256 avec les clés Entra (mises en cache, rechargées si une clé est inconnue),
  `iss` = `https://login.microsoftonline.com/{tid}/v2.0` avec le `tid` du jeton, `tid` présent et actif dans `PRTENTT`,
  `aud` = identifiant de l'inscription MCP, `exp` / `nbf`, `scp` contient `mcp.acces`.
- **Apache** (constat de l'essai, 07/12) : aujourd'hui le jeton fixe est contrôlé par Apache (`mcp-auth.conf`, `Require env mcp_authorized` sur tout le site) et l'en-tête `Authorization` est retiré avant le PHP. En mode `entra`, ces deux règles sont retirées pour l'instance concernée : c'est le PHP qui reçoit et vérifie le jeton.
- **Variables** : `MCP_AUTH` = `entra` | `token` (actuel) | vide (aucun contrôle, dev) ; `MCP_ENTRA_CLIENT_ID`. Défaut =
  comportement actuel (rétrocompatible, comme `MCP_TOKEN`).
- **Droits, à chaque appel d'outil**, en un seul point (avant l'appel du handler, pas dans chaque outil) :
  société de l'appel (paramètre `societe`, sinon déduite de la boîte mail, sinon défaut de l'instance) → dans le
  périmètre de l'instance → profil (§ 5.1) → AI00F → `STEssss` → famille de l'outil (refus par défaut, § 5.2) → option
  d'écriture si besoin. Un refus renvoie une erreur MCP lisible (« Vous n'avez pas accès au chiffre d'affaires de la
  société 31 »), sans dire si la société existe (comme `SOCIETE_INCONNUE` aujourd'hui).
- **Identité de l'appel jusqu'au handler** : `php-mcp/server` 3.0.2 n'a pas d'objet de contexte par requête. En mode
  `stateless`, l'identité est posée par l'intercepteur dans un porteur propre à la requête et lue par le contrôle des
  droits ; le builder vérifie que le traitement d'une requête ne peut pas s'entrelacer avec une autre (boucle ReactPHP).
- **Cache** des droits et correspondances : 5 minutes en mémoire (le serveur tourne longtemps).
- **Journal** : une ligne par appel (profil, tid/oid, outil, société, accepté / refusé).
- **Microsoft Copilot** (Copilot Studio) : l'agent appelle le MCP par un connecteur authentifié OAuth 2 sur la même
  inscription « NetPrint MCP » (déclarée comme application cliente, comme Claude).
  - Agent utilisé dans une conversation, avec l'authentification de l'utilisateur final : le jeton est **celui de la
    personne** (`oid` de l'utilisateur), donc ses droits — rien de particulier.
  - Agent autonome (déclenché par un événement, ex. un mail reçu) ou connecteur réglé avec les identifiants de son
    auteur : il n'y a pas d'utilisateur final, le jeton est **celui du compte qui a configuré la connexion**. Règle :
    ces agents utilisent un **compte Entra dédié** (ex. « agent-commandes »), rattaché à un **profil IBM i dédié** aux
    droits réduits (ex. `MCPCDE` seulement, société 8). Pas de jeton d'application sans utilisateur (`roles`) : le
    serveur n'accepte que des jetons délégués.
  - Comportement exact de Copilot Studio (envoi du paramètre `resource`, identité d'un agent autonome) à confirmer
    pendant l'essai de faisabilité.
- **Jeton partagé actuel** (`MCP_TOKEN`) : aucun appel automatique ne l'utilise sans personne derrière (à confirmer par
  David) ; le mode `entra` le remplace donc instance par instance, sans période où les deux sont acceptés.

### 5.5 Écran d'administration (NetPrint.Web, Noyau)

- **Accès** : programme PRT000P1 `PRTENTRA` (Total / Création / Suppression), sinon administrateurs AI00F (`ACUT3`).
- **Onglet Correspondances** : critères (organisation, profil, nom, société) puis bouton Rechercher — rien chargé à
  l'ouverture. Grille exportable : organisation, nom de l'utilisateur, objectId, société (« Toutes » pour 0), profil,
  liée le / par, dernière utilisation. Actions : **ajouter**, **modifier le profil ou la société**, **supprimer**
  (confirmation dans l'écran, pas de `confirm`).
- **Ajouter** : l'administrateur cherche l'utilisateur par son nom dans l'annuaire Microsoft de **sa propre
  organisation** (Graph, `GET /users?$search=…`, avec **son** jeton de connexion : droit délégué `User.ReadBasic.All`,
  sans droit d'application sur l'annuaire), choisit la personne (nom, adresse, objectId remplis), puis la société et
  le profil (vérifié dans AI00F, liste de choix F4). Secours si la recherche n'est pas possible (support Axilog dans une
  autre organisation, consentement refusé) : saisie de l'objectId copié du portail Entra ou du message de refus (§ 5.3).
- **Onglet Organisations** : liste de `PRTENTT`, ajout, activation / désactivation (désactiver coupe tout le monde de
  l'organisation, web et MCP).
- **Vue « Droits résultants »** d'une ligne (lecture seule) : sociétés accessibles et familles MCP autorisées, calculées
  avec les mêmes règles que le serveur PHP — pour répondre à « pourquoi n'ai-je pas accès ? ».
- **Vue « Droits MCP »** d'un profil : les familles `MCP*` avec leurs options, pour créer les lignes PRT000P1
  manquantes (refus par défaut). L'écriture de ces lignes passe par l'écran PRT000P1 existant (5250 / WinDev) tant que
  NetPrint.Web n'a pas le sien : à confirmer au moment du lot.
- Parcours Playwright dans `tests/NetPrint.Parcours`, comme pour tout écran.

### 5.6 Sécurité (validé par David, 04/12)

**Ce que la connexion Entra corrige** (références : `SECURITE.md`, audit du 27/11) :
- **M7** (aucune limite de tentatives, blocage QMAXSIGN des profils IBM i par un anonyme) : NetPrint ne reçoit plus de
  mot de passe au bureau ; tentatives, blocages et alertes relèvent d'Entra.
- **E2** (session jamais revalidée, jusqu'à 30 jours) : revérification de la correspondance et de l'organisation au plus
  toutes les 15 minutes (§ 5.3).
- MCP : le jeton fixe partagé, en clair sur le réseau, sans expiration, est remplacé par un jeton par personne, signé,
  valable environ une heure, avec les droits de la personne.
- Double authentification et accès conditionnel possibles (règles Microsoft de chaque client), journal de connexion
  central chez Microsoft.

**Exigences** (chacune devient un critère de recette) :

1. **Table de correspondance protégée** : `PRTENTU` et `PRTENTT` donnent accès à un profil, elles sont la clé de tout.
   Écriture réservée au compte de service des applications (droits de l'objet sur l'IBM i : `*PUBLIC *EXCLUDE`, lecture
   pour le compte du serveur MCP) ; aucun profil utilisateur ne peut les modifier en ODBC ou en 5250. Chaque ajout,
   modification ou suppression est tracé (qui, quand, avant / après) ; tables journalisées.
2. **Double authentification obligatoire** : les jetons v2 ne disent pas si elle a eu lieu (ni `amr` ni `acrs`,
   essai du 07/12, § 9). Elle est donc exigée par une **règle d'accès conditionnel « MFA »** chez chaque client sur les
   deux applications NetPrint (condition de mise en service, notée dans le guide d'installation) ; NetPrint ne la
   contrôle pas lui-même.
3. **MCP en HTTPS obligatoire** : claude.ai et Copilot Studio appellent le serveur depuis Internet, pas depuis le réseau
   local. Le compromis du 20/07 (HTTP sur réseau de confiance) ne vaut plus pour le mode `entra` : le serveur refuse de
   démarrer en `MCP_AUTH=entra` sans HTTPS (directement ou derrière un frontal qui le fait).
4. **Vérification du jeton sans faille** : bibliothèque JWT reconnue (pas de vérification écrite à la main), RS256
   seulement (refus de `none` et des algorithmes symétriques), clés lues chez Entra uniquement, contrôle de `iss`, `tid`,
   `aud`, `exp`, `nbf`, `scp`. Tests avec des jetons forgés : mauvaise signature, autre organisation, autre destinataire,
   expiré.
5. **Organisations autorisées seulement** : une application Entra ouverte à plusieurs organisations accepte par défaut
   n'importe laquelle ; le `tid` est contrôlé contre `PRTENTT` à chaque connexion web et à chaque appel MCP.
6. **Secret de l'inscription Entra** : certificat plutôt que mot de passe, hors du dépôt (magasin de certificats du
   serveur ou user-secrets en développement), date d'expiration suivie.
7. **Portes restantes** : le formulaire profil + mot de passe du bureau n'existe qu'en mode `Mixte`, interdit en
   production une fois la bascule faite. La connexion de l'atelier garde son mot de passe IBM i : la correction M7
   (limiteur de tentatives par adresse IP et par profil) reste à faire pour elle.

### 5.7 Découpage proposé

1. **Essai de faisabilité MCP** (jetable) : inscription Entra de test, connecteur claude.ai avec identifiant client
   déclaré **et** agent Copilot Studio, jeton reçu et vérifié par un petit script PHP en PASE (présence d'OpenSSL,
   bibliothèque JWT installable par Composer). Points de risque à lever d'abord : Entra v2 refuse le paramètre `resource`
   (RFC 8707) que les clients MCP envoient ; moyen de vérifier la double authentification (§ 5.6, point 2) — à vérifier
   avec les clients réels.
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
| Refus par défaut des familles MCP | sans ligne = refusé, lecture et écriture | David |
| Remplissage de la correspondance | B : liaison par l'administrateur, sans mot de passe IBM i | David |
| Déploiement | un serveur par client, pas de mélange de sociétés | David |
| Inscriptions Entra | deux par client (web + MCP), créées chez Axilog, consentement de l'administrateur du client | David |
| Adresse de l'essai MCP | `https://mcp.axilog.net` (Apache existant, toujours actif) | David |
| Tablettes de l'atelier | connexion actuelle inchangée | proposition |
| Agents sans utilisateur (Copilot autonome) | compte Entra dédié + profil IBM i dédié, pas de jeton d'application | proposition |

## 7. Points ouverts

- Aucun appel automatique n'utilise aujourd'hui `MCP_TOKEN` sans personne derrière (à confirmer).
- Noms définitifs des tables et des programmes PRT000P1 (vérifier qu'ils ne sont pas déjà pris dans `carto_tables.csv`).
- Écriture des lignes PRT000P1 `MCP*` : écran existant ou écran NetPrint.Web (§ 5.5).

## 8. Laissé au builder

Nommage des classes, emplacement exact (Socle pour l'OIDC et la session, Noyau pour la correspondance et l'écran),
bibliothèque JWT PHP, forme du porteur d'identité PHP, textes des messages, durée exacte du cache.

## 9. Résultats de l'essai de faisabilité

### 9.1 Copilot Studio, authentification de l'utilisateur (07/12/2026) — réussi

Inscriptions d'essai créées par David (administrateur) dans le tenant Axilog `406aef87-a61f-4f88-90ef-d100ae2aad2c` :
« NetPrint (essai) » `b6286ee9-4506-42ed-a670-13dded09c0e1`, « NetPrint MCP (essai) »
`86584e3e-0d9e-46fb-9d03-f0d48ffd897c`. Serveur PHP jetable sur l'IBM i (port 8890), derrière
`https://mcp.axilog.net/entra-essai/`. Outil MCP de Copilot Studio en OAuth 2.0 manuel (adresses Entra saisies à la
main, pas de découverte par les métadonnées), scope `api://<id MCP>/mcp.acces offline_access`.

Constats :
- Jeton **délégué v2** : `ver` 2.0, `iss` `https://login.microsoftonline.com/{tid}/v2.0`, `aud` = identifiant de
  l'inscription MCP (le GUID, pas `api://…`), `scp` = `mcp.acces`, `tid` et `oid` de l'utilisateur présents,
  `preferred_username` = son adresse. Les contrôles du § 5.4 passent tels quels.
- `azp` = l'inscription MCP elle-même, `azpacr` = 1 (client confidentiel, secret) : Copilot est déclaré sur la même
  inscription, comme prévu.
- **Vérification de la signature en PASE** : clés Entra (`discovery/v2.0/keys`) lues depuis l'IBM i (accès Internet et
  certificats corrects), extension OpenSSL présente (`openssl_verify` RS256 sur le certificat `x5c`). L'essai a vérifié
  à la main ; le serveur réel garde l'exigence du § 5.6 point 4 (bibliothèque JWT reconnue).
- Durée de vie du jeton : environ 88 minutes (`exp - iat` = 5 314 s).
- **Double authentification : rien dans le jeton d'accès** (ni `amr`, ni `acrs`). Le contrôle par le jeton est
  impossible côté MCP ; l'exigence passe par une **règle d'accès conditionnel** chez chaque client (§ 5.6), sur les deux
  inscriptions.
- Apache devait laisser passer l'en-tête `Authorization` (voir § 5.4).

### 9.2 Web, OIDC sur « NetPrint (essai) » (07/12/2026) — réussi

Page jetable ASP.NET (`Microsoft.AspNetCore.Authentication.OpenIdConnect`, code + PKCE, autorité
`https://login.microsoftonline.com/organizations/v2.0`, émetteur vérifié contre la liste des organisations autorisées),
sur `http://localhost:5100`.

Constats :
- **SSO** : navigateur déjà connecté à Microsoft 365 → aucun mot de passe. Seul l'écran de consentement (« faites-vous
  confiance à cette application ») s'affiche à la première connexion ; le consentement de l'administrateur du client
  (étape 2 de la mise en service, § 5.2 bis) le supprime pour tous ses utilisateurs.
- **Retour sans rien saisir** après suppression du cookie local : la revalidation et la reconnexion après expiration
  de la session NetPrint (§ 5.3) seront transparentes tant que la session Microsoft est ouverte.
- Jeton d'identité : `tid`, `oid`, `name`, `preferred_username`, `email`, `sid`. **Même `oid` que dans le jeton reçu
  par le MCP** (§ 9.1) : une seule correspondance par personne sert au web et au MCP. Le `sub` diffère d'une
  inscription à l'autre (calculé par application) : ne pas l'utiliser comme clé.
- **Pas de `amr`** dans le jeton d'identité v2 non plus : la double authentification est exigée par l'accès
  conditionnel du client (décision du § 9.1 confirmée), NetPrint ne la contrôle pas. La tâche 4 du plan (`Mfa` lu dans
  `IdentiteEntra`) est à retirer.

### 9.3 Reste à essayer

- Copilot Studio en agent autonome / identifiants de l'auteur : `oid` reçu.
- claude.ai (connecteur personnalisé) : paramètre `resource` envoyé et accepté ou non par Entra.
