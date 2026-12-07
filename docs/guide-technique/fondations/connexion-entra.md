# Connexion Microsoft Entra ID

Les utilisateurs du bureau peuvent se connecter à NetPrint.Web avec leur compte Microsoft 365 (SSO), au lieu du profil
et du mot de passe IBM i. Conception et résultats de l'essai : `docs/superpowers/specs/2026-12-04-connexion-entra-id-design.md`.
Ce guide décrit **ce que fait le code** et **comment mettre un client en service**.

La connexion ne remplace pas les droits : l'identité Microsoft (**organisation `tid` + utilisateur `oid`**) mène à un
**profil NetPrint**, et ce sont les droits de ce profil (AI00F, PRT000P1 `STEssss`) qui s'appliquent.
Les tablettes de l'atelier gardent leur connexion actuelle (profil IBM i + mot de passe), inchangée.

## 1. Fonctionnement

1. `/connexion` envoie vers Microsoft (`/compte/entra`, flux « authorization code » + PKCE, Microsoft.Identity.Web 4.18.0).
   Aucune saisie si la session Microsoft est ouverte.
2. Au retour (`/compte/entra/retour`, `EndpointsEntra`), l'identité est lue dans un cookie temporaire (`Entra.Externe`,
   10 minutes), puis `ConnexionEntraService` contrôle :
   - l'organisation est présente et active dans `PRTENTT`, sinon refus (message avec son identifiant) ;
   - l'utilisateur a au moins une correspondance dans `PRTENTU`, sinon « n'est rattaché à aucun profil NetPrint », avec son
     nom et son objectId à transmettre à l'administrateur ;
   - pour chaque société : le profil de la ligne de cette société, sinon de la ligne « toutes » (société 0), sinon pas
     d'accès. Puis les contrôles de `ControleAcces`, les mêmes qu'une connexion IBM i sans le mot de passe : profil déclaré
     dans AI00F, société existante, `STEssss` différent de `**`.
3. Une seule société accessible : session ouverte. Plusieurs : page `/connexion/societe` (la dernière société utilisée,
   mémorisée dans un cookie, est proposée). La société choisie est **toujours recontrôlée** côté serveur.
   On arrive sur ces pages par une **page relais** de notre site (`PageSuite`), pas par une redirection : venant de
   Microsoft, le navigateur n'enverrait pas le cookie de session (`SameSite=Strict`), et le jeton anti-falsification du
   choix de société ne correspondrait plus à l'envoi du formulaire (400). Si une session NetPrint est **déjà ouverte par
   la même identité Microsoft** (retour du consentement de l'annuaire, nouveau clic sur « Se connecter avec Microsoft »)
   et que sa société reste accessible avec le même profil (recontrôlé par `ConnexionEntraService`), le choix est sauté.
4. La session NetPrint est le cookie habituel (`SessionNetPrint`), avec en plus les claims `tid` et `oid`. La date de
   dernière utilisation (`PRTENTU.EUTIL`) est mise à jour.

Le profil peut changer avec la société (une ligne par société) : le changement de société des Paramètres reprend la
même résolution.

**Une correspondance ne peut pas exclure une société.** Pour limiter un utilisateur : une ligne par société autorisée,
ou la ligne « toutes » et la société interdite sur le profil (`STEssss` = `**` dans PRT000P1).

### Révocation (revalidation des sessions)

`RevalidationSession` (Socle), branchée sur la validation du cookie : **au plus toutes les 15 minutes**, sur une requête
HTTP, on vérifie que l'organisation est toujours active, que la correspondance mène au même profil et que ce profil
reste déclaré et autorisé sur la société. Sinon la session est coupée. Si DB2 est injoignable, la session est conservée
(nouvel essai à la requête suivante). Les sessions IBM i et atelier ne sont jamais touchées.

La date de la dernière vérification est une **propriété du cookie** (`AuthenticationProperties.Items`), **pas un claim** :
le jeton anti-falsification des formulaires est lié à l'empreinte des claims (la session n'a ni `sub` ni
`NameIdentifier`) ; un claim réécrit toutes les 15 minutes rendrait invalides les formulaires déjà affichés
(« Se déconnecter », Paramètres : 400).

Limites à connaître :

- **un écran interactif déjà ouvert** (circuit Blazor) n'est coupé qu'au **prochain chargement de page** ;
- un compte désactivé dans Entra n'est pas vu avant la fin de la session : supprimer la correspondance (ou désactiver
  l'organisation) est ce qui coupe l'accès.

## 2. Configuration de NetPrint.Web

| Clé | Rôle |
| --- | --- |
| `Authentification:Mode` | `IbmI` (défaut si absent ou vide), `Mixte` ou `Entra`, insensible à la casse. Toute autre valeur (faute de frappe, nombre) arrête le démarrage. |
| `Entra:ClientId` | Identifiant de l'inscription Entra « NetPrint – <client> ». |
| `Entra:Certificat` | **Production** : empreinte du certificat, lu dans `LocalMachine/My` du serveur. |
| `Entra:SecretClient` | **Développement** seulement (user-secrets), jamais dans le dépôt. |
| `Authentification:EssaisParMinute` | Essais de connexion par mot de passe, par minute et par adresse IP (défaut 5). |

**Le démarrage échoue** si `Authentification:Mode` n'est pas l'un des trois modes (« Authentification:Mode inconnu : … (IbmI,
Mixte ou Entra) ») : une faute de frappe ne ramène plus silencieusement au mode `IbmI`. Hors du mode `IbmI`, il échoue
aussi si `Entra:ClientId` est vide, ou si ni `Entra:Certificat` ni `Entra:SecretClient` n'est renseigné. En mode `IbmI`, aucun schéma Microsoft n'est enregistré et aucun point d'entrée
`/compte/entra` n'existe : sans les tables ci-dessous, la connexion par profil IBM i fonctionne comme avant.

Comportement de la page `/connexion` selon le mode :

- `IbmI` : formulaire profil + mot de passe seul ;
- `Mixte` : bouton « Se connecter avec Microsoft » **et** formulaire (mode de transition) ;
- `Entra` : départ immédiat vers Microsoft ; pas de formulaire. Un message d'erreur arrête la redirection, de même que
  la **déconnexion** : « Se déconnecter » mène à `/connexion?deconnecte=1`, qui affiche « Vous êtes déconnecté. » et le
  bouton « Se connecter avec Microsoft » (sans cela, la session Microsoft encore ouverte reconnecterait aussitôt).
  La session Microsoft elle-même n'est pas fermée.

Le limiteur d'essais (`LimiteConnexion`) ne protège que les connexions par mot de passe (bureau en `IbmI` / `Mixte`, et
atelier), pas la connexion Microsoft.

## 3. Mettre un client en service

Rappel du contexte : **un serveur par client**, deux inscriptions Entra **par client**, créées **dans l'organisation
Axilog** (jamais chez le client), restant ouvertes à plusieurs organisations (celle du client et celle d'Axilog, pour le
support). Chaque serveur a son propre certificat.

1. **Axilog crée l'inscription web** « NetPrint – <client> » : multilocataire, adresse de retour du serveur du client
   (`https://<serveur>/signin-oidc`), certificat du serveur (ou secret en essai). Les inscriptions « (essai) » servent au
   développement. (L'inscription « NetPrint MCP – <client> » ne concerne pas NetPrint.Web ; voir § 6.)
2. **Certificat** : installé dans le magasin `LocalMachine/My` du serveur (le compte du site doit pouvoir lire sa clé
   privée), sa partie publique déposée dans l'inscription ; l'empreinte va dans `Entra:Certificat`. Noter la date
   d'expiration et la suivre.
3. **Consentement administrateur** : l'administrateur Microsoft du client ouvre
   `https://login.microsoftonline.com/<tenant du client>/adminconsent?client_id=<ID de l'application>`. L'application
   rejoint ses « Applications d'entreprise » : il y choisit qui y accède et y ajoute sa règle de sécurité (§ 4). Sans ce
   consentement, chaque utilisateur voit un écran de confiance à la première connexion.
4. **Tables** : script `db/db2/20261207-1900_PRTENT_connexion_entra.sql` (une fois, par son auteur, après la fusion,
   bibliothèque à adapter). Il crée `PRTENTT` (organisations autorisées), `PRTENTU` (correspondances) et `PRTENTH`
   (historique des changements). Elles sont **journalisées** (`STRJRNPF`, images avant et après), déjà faites sur NP11F
   le 07/12/2026.
5. **Droits de l'objet** (`GRTOBJAUT`, en commentaire à la fin du script) : `*PUBLIC *EXCLUDE` sur les trois tables,
   `*CHANGE` pour le compte de service de NetPrint.Web, `*USE` pour celui du serveur MCP. Ces tables donnent accès à un
   profil : aucun utilisateur ne doit pouvoir les modifier en ODBC ou en 5250. **À appliquer pour chaque client** (pas
   encore fait sur NP11F).
6. **Droit d'administration** : créer dans PRT000P1 une ligne du programme `PRTENTRA` pour le profil de l'administrateur
   NetPrint du client (ou son groupe AI00F), avec une option Total différente de `**`. Le droit est **à refus par
   défaut** : sans ligne explicite, l'écran est refusé et l'entrée « Connexions Microsoft » du menu utilisateur
   n'apparaît pas (aucun repli sur les administrateurs AI00F). **Ce droit permet de rattacher n'importe quel compte
   Microsoft (y compris le sien) à n'importe quel profil** : il se donne comme un droit d'administrateur.
7. **Organisation** : dans l'écran `/administration/connexions`, onglet Organisations, ajouter l'organisation du client
   (son `tenantId`, un nom). Désactiver une organisation coupe tous ses utilisateurs à la revalidation suivante.
8. **Correspondances** : onglet Correspondances, ajouter chaque utilisateur (§ 5).
9. **Bascule** : `Authentification:Mode` = `Mixte`, essai avec quelques utilisateurs, puis `Entra` quand tout le monde
   est rattaché. Le mode `Mixte` ne doit pas rester en production une fois la bascule faite. Retour arrière : repasser à
   `IbmI`.

## 4. Exigence chez le client : double authentification

**Les jetons Microsoft ne disent pas si la double authentification a eu lieu** : essai du 07/12/2026, ni `amr` ni `acrs`,
ni dans le jeton d'identité (web) ni dans le jeton d'accès (MCP). NetPrint ne peut donc pas la contrôler.
**Condition de mise en service : le client doit avoir une règle d'accès conditionnel « MFA »** (Microsoft Entra,
accès conditionnel) visant l'application NetPrint (et, plus tard, l'application MCP). À vérifier avec lui avant la bascule
en mode `Entra`.

## 5. Écran d'administration `/administration/connexions`

Menu utilisateur, « Connexions Microsoft », réservé aux profils ayant une ligne PRT000P1 `PRTENTRA` (§ 3, point 6).

- **Correspondances** : rien chargé à l'ouverture ; critères (organisation, profil, nom, société) puis Rechercher ; grille
  exportable. Ajouter, modifier le profil ou la société, supprimer (confirmation dans l'écran). Le profil saisi est vérifié
  dans AI00F. Société 0 = « Toutes ».
- **Ajout par recherche dans l'annuaire** : l'administrateur cherche la personne par son nom dans l'annuaire Microsoft de
  **sa propre organisation** (Microsoft Graph, droit délégué `User.ReadBasic.All`, avec son propre jeton). Conditions :
  l'administrateur doit s'être connecté **par Microsoft** (pas avec un profil IBM i) et **ne pas être invité (B2B)**
  d'une autre organisation, et consentir à `User.ReadBasic.All` (demandé au moment voulu). Le jeton est gardé **en
  mémoire** : après un redémarrage du serveur, il faut autoriser de nouveau. Secours : saisir l'objectId copié du
  portail Entra ou du message de refus affiché à l'utilisateur (§ 1, point 2).
- **Organisations** : liste de `PRTENTT`, ajout, activation / désactivation.
- **Droits résultants** d'une ligne (lecture seule) : sociétés accessibles et familles MCP, pour répondre à « pourquoi
  n'ai-je pas accès ? ».
- Chaque changement est écrit dans `PRTENTH` (qui, quand, avant / après) dans la même transaction.

## 6. Droits du serveur MCP : en attente

Le serveur MCP (PHP) fera, plus tard, vérifier le jeton Entra par lui-même et lira les mêmes tables. **Décision de David
du 08/12/2026 : les droits MCP (`MCPCA`, `MCPDEVIS`, `MCPCDE`, `MCPFACADE`, `MCPPROD`, `MCPACHAT`, `MCPCLIENT`) ne sont pas
créés dans PRT000P1** ; ils attendent le nouveau modèle de droits « Administration » (projet à part, bascule d'un seul
coup). **Ne créer aucune ligne `MCP*`.** L'écran d'administration affiche donc ces familles « Refusé (aucune ligne) » :
c'est normal pour l'instant. La liste est dans `FamillesMcp` (Noyau).

## 7. Pièces

| Pièce | Rôle |
| --- | --- |
| `Socle/Session/ConnexionEntra.cs` | Modes, lecture de la configuration, schéma OpenID Connect, échec au retour |
| `Socle/Session/AdresseRetour.cs` | Adresse de retour toujours locale à l'application |
| `Socle/Session/RevalidationSession.cs` | Revalidation des sessions (15 minutes) |
| `Web/Compte/EndpointsEntra.cs` | Départ, retour, choix de société, ouverture de session |
| `Web/Compte/LimiteConnexion.cs` | Limite d'essais par mot de passe |
| `Noyau/Utilisateurs/ConnexionEntraService.cs` | Organisation, correspondances, résolution du profil par société |
| `Noyau/Utilisateurs/ControleAcces.cs` | AI00F, société, `STEssss` (commun IBM i et Microsoft) |
| `Noyau/Utilisateurs/ControleSessionEntra.cs` | Contrôle appelé par la revalidation |
| `Noyau/Utilisateurs/CorrespondancesEntra*.cs` | Lecture et écriture de `PRTENTT` / `PRTENTU` / `PRTENTH` (DB2) |
| `Noyau/Utilisateurs/AdministrationEntraService.cs` | Écran d'administration, droit `PRTENTRA` |
| `Noyau/Utilisateurs/FamillesMcp.cs` | Programme `PRTENTRA` et familles MCP (affichage) |

## 8. À savoir pour l'exploitation

- **Adresse vue par le limiteur d'essais** : sous IIS, `web.config` déclare `hostingModel="inprocess"`, qui donne
  normalement la vraie adresse du client. Le problème est ailleurs : **un proxy inverse ou une traduction d'adresses
  (NAT) séparés, devant le serveur**, font voir leur propre adresse tant que les en-têtes transmis (`X-Forwarded-For`)
  ne sont pas pris en compte (**pas encore fait**, à traiter au déploiement selon l'installation du client) ; tous les
  utilisateurs partagent alors le même quota.
- Le retour de Microsoft passe par `https://<serveur>/signin-oidc` : l'adresse de retour déclarée dans l'inscription doit
  correspondre exactement à l'adresse publique du serveur.
- Un échec au retour (annulation, cookie expiré) ramène à `/connexion` avec un message ; seul le message est journalisé,
  jamais de jeton.
- Le jeton d'identité fournit `tid`, `oid`, `name`, `preferred_username`. Le `sub` change d'une inscription à l'autre : il
  n'est jamais utilisé comme clé. Le `oid` est le même sur le web et sur le MCP : une correspondance sert aux deux.
