# Administration et droits : un modèle neuf, un seul endroit

Date : 08/12/2026. Statut : **à valider par David** (réponses du 08/12 intégrées). Auteur : étude menée avec David.
Lié à : `2026-12-04-connexion-entra-id-design.md` (connexion Microsoft, branche `noyau/connexion-entra`).

Les passages marqués *(proposition)* sont des choix faits pendant la rédaction, à corriger à la relecture ; le reste
vient de David ou du code existant.

## 1. Intention

Aujourd'hui les droits de NetPrint sont réglés à six endroits qui ne se connaissent pas (PRT000P1 par l'écran WinDev
« Sécurité » bâti sur le menu PRTMENP1, `STEssss`, B000F pour le représentant limité, USERS_TAB pour les tablettes,
PRT010 pour la facturation électronique, et bientôt les correspondances Microsoft). Axilog les règle pour la plupart
des clients ; c'est lourd, et le web en a hérité les incohérences (annexe A).

On veut **un seul endroit dans NetPrint.Web** pour administrer qui peut faire quoi, et **un modèle de droits neuf**,
pensé comme les clients pensent : par **service**, avec des différences pour les chefs de service et la direction.
Ce modèle est débarrassé de l'ancien NetPrint ; des scripts font le passage de l'un à l'autre.

## 2. Objectifs, non-objectifs, anti-objectifs

**Objectifs**
- Une seule liste d'utilisateurs (bureau et atelier), un seul service de contrôle des droits, un seul espace
  d'administration.
- Droits donnés par service et par niveau (membre, chef de service, direction), par société ; modèles types fournis
  par Axilog, adaptables par le client ; copie des droits d'un utilisateur sur un autre ; accès restreint à quelques
  fonctions pour les utilisateurs très limités.
- Tout y entre : correspondance Microsoft → utilisateur, sociétés, modules et actions, portée des données
  (« mes dossiers » / « tous les dossiers »), MCP, tablettes, facturation électronique.
- **Refus par défaut** partout : ce qui n'est pas donné est refusé.
- Reprise automatique des droits existants : rien à ressaisir pour démarrer, hors les cas ambigus que la reprise
  liste elle-même (§ 5.9).

**Non-objectifs**
- Refaire l'écran WinDev « Sécurité » à l'identique (arbre du menu, 8 options par programme).
- Sous-équipes dans un service (équipe Export / France avec chacune son chef) : « équipe = service » (David). La
  règle « le responsable voit les BL de son équipe » d'EXP010S n'est donc pas reprise.
- Supprimer la connexion par identifiant et mot de passe des tablettes : les opérateurs n'ont pas forcément de
  compte Microsoft (David).
- Tenir les anciennes tables à jour en continu après la bascule : la bascule abandonne l'existant (David, § 5.10).

**Anti-objectifs** (ce serait un échec même si ça marche)
- Deux logiques de droits qui cohabitent durablement dans le web (crainte exprimée par David).
- Un utilisateur qui perd un accès qu'il avait, ou en gagne un qu'il n'avait pas, le jour de la bascule, sans que
  l'administrateur l'ait vu avant.
- Un modèle si fin qu'il faut de nouveau Axilog pour le régler.

## 3. Contraintes

- Pilote sur DB2 (NP11F de test), PostgreSQL ensuite : SQL dans les classes `…Db2`, tables neuves.
- Un serveur par client, plusieurs sociétés par serveur ; les droits sont par société.
- AI00F porte aussi des données qui ne sont pas des droits : initiales (ACINI), fabricant (ACFAB), adresses mail
  (ACMEL, ACMELE), nom. **B000F est le fichier des représentants** (clé société + représentant, taux de commission
  lu par les devis) : il reste lu pour le métier ; seuls le lien profil → représentant (IPROF) et la limitation
  (ILIMIT) passent au modèle neuf.
- Deux développeurs : la conversion touche les modules de Julien (Offres, etc.) comme ceux de David ; l'équipe
  fusionne vite et ne garde pas de demandes de fusion empilées.
- NP11F est partagée : la reprise n'y écrit que dans les tables neuves ; le script nouveau → ancien (§ 5.9) n'y est
  essayé que sur une copie de PRT000P1.
- Le serveur MCP (PHP, dépôt `mcp-netprint`) lira le même modèle, en lecture seule.

## 4. Approches

### 4.1 Où vivent les droits — **décidé : modèle neuf** (David)
- **Modèle neuf, tables neuves, scripts de passage** — retenu. Permet les services, les niveaux, la portée des
  données, l'accès restreint et le refus par défaut, qui n'entrent pas dans PRT000P1.
- Nouvel écran écrivant dans les anciennes tables (PRT000P1, USERS_TAB, PRT010) — écarté : garde la lourdeur et les
  incohérences, et l'écran WinDev ne sait pas afficher des codes de plus de 6 caractères ni hors menu.

### 4.2 Comment on y passe — **décidé : bascule d'un coup, préparée « éteinte » derrière un interrupteur** (David)
- **A'. Fusionner éteint, puis un seul interrupteur** — retenu le 08/12. Tous les contrôles passent par le service
  unique avec le nom du nouveau droit ; un réglage choisit qui répond : l'ancien (traduction vers PRT000P1) ou le
  nouveau modèle. Le travail est fusionné par petits lots, sans effet tant que l'interrupteur est sur « ancien » ;
  la bascule est un changement de configuration, par client ; un nettoyage final supprime la position « ancien ».
  Coût : la traduction vers l'ancien est du code jetable, et le nettoyage ne doit pas être oublié (garde-fous § 5.10).
- A. Bascule d'un coup sur une branche de longue durée — préférée d'abord par David, puis remplacée par A' : la
  branche toucherait ≈ 280 points dans tous les modules, en conflit permanent avec `main`, avec une énorme fusion
  finale difficile à relire et un retour arrière par réinstallation.
- B. Par étapes (le nouveau modèle décide d'abord pour Microsoft et MCP, puis les sociétés, puis module par module) —
  écarté par David : deux logiques décideraient en même temps, selon le module.

Dans A' il n'y a jamais deux logiques dans les écrans : une seule décide pour toute l'application, selon
l'interrupteur.

### 4.3 Qui définit le contenu des services — **décidé : modèles types adaptables** (David)
Axilog fournit des modèles types ; le client peut les adapter et en créer. Catalogue figé ou tout libre : écartés.

## 5. Conception

### 5.1 L'utilisateur
Une personne = un utilisateur NetPrint (David : une seule liste), commun à toutes les sociétés du serveur.
- **Fiche** : nom, initiales, fabricant O/N, adresses mail interne et externe, actif O/N, date de dernière connexion.
  Après la bascule, le web lit ces données dans le nouveau modèle, plus dans AI00F. *(proposition)*
- **Par société** (David, réponse 4) :
  - un **code** de 10 caractères, celui qui est écrit dans les tables métier (« créé par », « modifié par ») : le
    profil AI00F que la personne utilisait sur cette société. Le plus souvent c'est le même partout ; une personne
    qui avait plusieurs profils garde chacun sur sa société. Pour un compte de tablette sans profil : son login
    USERS_TAB ;
  - un **code représentant** (repris de B000F), utilisé pour la portée « mes dossiers » et pour imposer le
    représentant à la création d'un devis ou d'une commande.
- **Moyens de connexion**, tous facultatifs (§ 5.7) : compte Microsoft ; accès tablette ; profil IBM i (transition).
- Un utilisateur désactivé ne se connecte plus, par aucun moyen ; ses sessions ouvertes sont coupées à la
  revérification (§ 5.6).

### 5.2 Services, niveaux, modèles types
- Un **service** est une équipe (Commercial, ADV, Atelier, Magasin, Achats, Comptabilité, Direction…) : un nom et
  la liste des droits qu'il donne, **par niveau**. Les services sont **communs à toutes les sociétés du serveur**
  (David, réponse 5) ; c'est l'affectation d'un utilisateur à un service qui est par société.
- Trois **niveaux**, cumulatifs : *membre* ⊂ *chef de service* ⊂ *direction*. Un niveau ajoute des actions ; il
  n'en retire jamais. Il donne aussi la portée par défaut (§ 5.5).
- **Modèles types** livrés par Axilog avec l'application (données de référence versionnées dans le dépôt). À
  l'installation ils sont copiés chez le client, qui peut cocher / décocher des droits, renommer, créer un service.
  Un service du client garde la trace du modèle dont il vient.
- **Nouvelle fonction de NetPrint** : son droit est déclaré avec les modèles types qui le reçoivent ; à la mise à
  jour, il est ajouté aux services du client issus de ces modèles, et l'administration le signale (« 3 droits
  ajoutés par la mise à jour »). Un droit n'est jamais retiré automatiquement. *(proposition)*
- **Droits d'équipe** : changer un droit du service le change pour tous ses membres (David : équipe = service).

### 5.3 Le catalogue des droits
- Un **droit** est une action nommée, lisible par un administrateur : « Commandes : supprimer », « Factures :
  édition définitive », « Encours : forcer le dépassement », « Tablette : déclaration de fabrication », « MCP :
  chiffre d'affaires », « Administration : gérer les utilisateurs ».
- Chaque module **déclare ses droits dans son code** (à côté de `DescriptionModule`, à la place de `Programme`) :
  code stable, libellé, groupe d'affichage, et s'il est sensible à la portée des données. Le catalogue affiché à
  l'administration est la réunion de ces déclarations : rien à saisir à la main.
- Une table technique « droits connus » est alimentée au démarrage depuis ces déclarations : elle sert à repérer
  les droits nouveaux d'une mise à jour (§ 5.2) et au serveur MCP. *(proposition)*
- Chaque module déclare aussi **un droit d'accès** (« Devis : accéder »). Sans lui : module absent du menu, écrans,
  API **et recherche globale** refusés.
- Granularité : celle des contrôles d'aujourd'hui (annexe A, ≈ 160 points pour ≈ 35 programmes), regroupés quand
  ils vont toujours ensemble. Ordre de grandeur visé : **60 à 90 droits**, pas 280 (35 programmes × 8 options).
  *(proposition)*
- `DOS500C`, dont l'option Total est ignorée en Ventes et appliquée en Production, donne deux droits distincts.
- Les modules sans contrôle aujourd'hui (Disponibilité, Proformas, BL, Livraisons, Sorties de fabrication, Clients,
  Événements, paramétrage des offres, journal des incidents) reçoivent au moins un droit d'accès et un droit de
  modification.

### 5.4 Ce qu'on donne à un utilisateur
Pour chaque **société** où il travaille :
- **un ou plusieurs services, chacun avec un niveau** (petites structures : Commercial + ADV) ; ses droits sont la
  réunion ;
- ou un **accès restreint** : pas de service, une courte liste de droits choisis un à un (l'idée de l'ancien menu
  personnalisé, sans sa mécanique). Son accueil ne montre que ces fonctions. *(proposition : limite indicative de
  10 droits, non bloquante)*
- des **exceptions personnelles**, en plus ou en moins d'un service (« Martine, en plus : MCP devis » ; « Paul, en
  moins : supprimer une commande »). Le retrait l'emporte sur tout.
- Un utilisateur sans rien sur une société n'y a pas accès : c'est ce qui remplace `STEssss` (et permet enfin
  « toutes les sociétés sauf la 31 »).
- **Copier les droits d'un utilisateur sur un autre** : copie des services, niveaux, sociétés, portée et exceptions,
  code représentant à blanc ; copie à un instant donné, pas un lien. *(David ; « pas un lien » : proposition)*

### 5.5 La portée des données
Remplace le « représentant limité » (B000F ILIMIT), recopié cinq fois aujourd'hui.
- Deux portées sur les données commerciales d'une société : **mes dossiers** (ceux de mon code représentant) ou
  **tous les dossiers**. Le chef des commerciaux voit toutes les données commerciales de la société, sans filtre
  par équipe (David, réponse 2) : il n'y a donc pas de portée intermédiaire « tout le service ».
- **Valeur par défaut, donnée par le niveau** : membre d'un service marqué « membres limités à leurs dossiers »
  (Commercial) → mes dossiers ; membre d'un autre service (ADV, Comptabilité), chef de service, direction → tous.
- **Réglable par utilisateur et par société** (David, réponse 1) : sur l'affectation, l'administrateur peut forcer
  « mes dossiers » ou « tous les dossiers » ; ce réglage l'emporte sur la valeur du niveau. Un commercial non limité
  reste donc simple membre : il ne gagne aucune action.
- Elle ne s'applique qu'aux droits déclarés « sensibles à la portée » (clients, devis, commandes, dossiers, BL,
  factures, comme aujourd'hui), y compris dans la recherche globale et à l'ouverture d'une fiche par son adresse.
- « Mes dossiers » sans code représentant sur la société = ne voit rien (comme ILIMIT = 'O' aujourd'hui).
- Plusieurs services : la portée la plus large l'emporte. Accès restreint et exception « en plus » : « mes
  dossiers » si l'utilisateur a un code représentant sur la société, sinon « tous », sauf réglage. *(proposition)*

### 5.6 Un seul service de contrôle
- Dans le Noyau : `IDroits` — `PeutAsync(droit)`, `ExigerAsync(droit)`, `PorteeAsync(droit)`, `DroitsAsync()` (pour
  griser les boutons). Utilisateur et société viennent de la session (`IUtilisateurCourant`), jamais d'un paramètre.
- **Un seul refus** : `AccesRefuseException` → 403 pour une API, écran « Accès refusé » pour une page. Les cinq
  signaux actuels disparaissent au fur et à mesure que les modules sont convertis.
- **Deux sources derrière le service**, choisies par le réglage `Droits:Modele` (§ 5.10) :
  - `Ancien` : chaque droit du catalogue porte sa traduction (programme PRT000P1 + option, ou droit `AUTO_*`, ou
    « toujours permis » pour les modules sans contrôle aujourd'hui) ; la portée vient de B000F (ILIMIT). Réponse
    identique à celle d'aujourd'hui, incohérences comprises. Toute cette traduction vit à un seul endroit du Noyau ;
  - `Nouveau` : services, niveaux, affectations, exceptions.
- Les droits d'un utilisateur sur une société sont calculés une fois et gardés en mémoire quelques minutes ; toute
  modification à l'administration vide ce cache.
- **Revérification des sessions pour les trois moyens de connexion** : aujourd'hui elle n'existe que pour les
  sessions Microsoft. Elle est étendue aux sessions IBM i et tablette (utilisateur toujours actif, société toujours
  accessible), toutes les 15 minutes.
- **Lecture des droits impossible = action refusée** avec un message « droits indisponibles », pas « accès
  refusé » ; la session est gardée pendant une panne de la base (comme aujourd'hui pour Microsoft).
- Les neuf lecteurs de PRT000P1, les cinq lecteurs de B000F (ILIMIT), `IDroitsProgrammes`, `IDroitsSocietes`,
  `ModulesAutorises`, `ControleAcces` (partie AI00F / STE), `Journal:Profils` sont remplacés par ce service.
- Mode démo (développement sans base) : un utilisateur fictif avec le niveau direction sur une société fictive.

### 5.7 Les moyens de connexion
- **Microsoft (Entra ID)** : la correspondance (organisation, objectId) pointe vers **l'utilisateur**, plus vers un
  profil par société : ce sont les affectations (§ 5.4) qui disent où il travaille, et la fiche (§ 5.1) quel code il
  porte sur chaque société. Les tables `PRTENTT` / `PRTENTH` restent, `PRTENTU` est reprise.
- **Tablette** : identifiant + mot de passe d'atelier, sur la fiche de l'utilisateur. Le mot de passe est repris tel
  quel (MD5) et **re-haché à la première connexion réussie** (`PasswordHasher` d'ASP.NET Core) ; l'administrateur
  peut le réinitialiser. Les droits `AUTO_*` deviennent des droits du catalogue (les trois qui ne protègent rien ne
  sont pas repris). La tablette respecte désormais les sociétés de l'utilisateur. *(proposition)*
- **Profil IBM i + mot de passe** : conservé comme moyen de connexion tant que `Authentification:Mode` ≠ `Entra` ;
  le mot de passe est toujours vérifié par l'IBM i, mais les droits viennent du modèle choisi par l'interrupteur.
- Une même personne peut avoir un compte Microsoft pour le bureau et un accès tablette pour l'atelier (David).

### 5.8 L'espace Administration
Entrée « Administration » du portail (tuile et menu), visible avec un droit d'administration. Écrans :

```
Administration
├─ Utilisateurs      recherche ; fiche : identité, moyens de connexion, par société : code, représentant,
│                    services + niveau, portée, accès restreint, exceptions ; « Droits résultants » (ce qu'il
│                    peut faire, et d'où ça vient) ; Copier depuis… ; Désactiver
├─ Services          liste ; fiche : droits par niveau (grille droits × 3 niveaux), membres, modèle d'origine,
│                    « Comparer au modèle type »
├─ Connexions        organisations Microsoft autorisées ; recherche dans l'annuaire (écran actuel, rangé ici)
├─ Reprise           état de la reprise, écarts à traiter, relance (§ 5.9)
└─ Journal           historique des changements de droits (qui, quand, avant / après) ; journal des incidents
```

- « Droits résultants » répond à la question du support : *pourquoi Paul ne peut-il pas supprimer cette commande ?*
- **L'espace n'est utilisable qu'en position `Nouveau`**, sauf l'écran Reprise et la consultation, ouverts en
  position `Ancien` pour préparer la bascule. *(Écart du 08/12, **confirmé par David le 09/12/2026** : « il faut pouvoir accéder aux panneaux d'administration même si l'interrupteur est sur Ancien, ne serait-ce que pour tester » ; les écrans de modification
  enregistrent aussi en position `Ancien`, pour pouvoir être essayés et pour préparer la bascule ; le premier
  enregistrement ferme la reprise, l'écran le fait confirmer ; rien de ce qui est réglé ne s'applique avant `Nouveau`.)* Tant que l'interrupteur est sur `Ancien`, l'écran actuel des
  connexions Microsoft (droit `PRTENTRA`) reste en service.
- **Droits d'administration**, eux-mêmes dans le catalogue, **donnés par société** (David, réponse 5) : « gérer les
  utilisateurs » sur la société 8 permet de régler les affectations, la portée et les exceptions sur la société 8
  seulement. Ce qui est commun au serveur (créer ou désactiver un utilisateur, ses moyens de connexion, les
  services, les connexions Microsoft, la reprise) demande ce droit **sur toutes les sociétés du serveur**.
  *(proposition pour la partie commune)*
- Un administrateur ne peut pas se retirer son propre droit d'administration ni désactiver le dernier administrateur
  du serveur. *(proposition)*
- **Amorçage** : la reprise crée un premier administrateur du serveur (un utilisateur désigné par Axilog).
- Charte habituelle : rien chargé à l'ouverture, grilles exportables, confirmations dans l'écran.

### 5.9 La reprise et les scripts de passage
**Ancien → nouveau**, par client, rejouable tant que l'interrupteur est sur `Ancien`. Elle doit reproduire ce que
le web répond aujourd'hui, pas ce que les tables semblent dire :
1. **utilisateurs** : un par profil AI00F, un par compte USERS_TAB, rapprochés quand login = profil. Les profils
   d'une même personne (repérés par `PRTENTU` : même compte Microsoft, profils différents selon la société) sont
   proposés à la fusion ; les autres doublons, les logins de plus de 10 caractères ou en conflit vont dans les
   écarts, à fusionner à la main dans l'écran Reprise ;
2. **sociétés** : toutes les sociétés du serveur **sauf** celles que `STEssss` interdit au profil ou à son groupe
   (sans ligne, la société est autorisée). Un opérateur tablette sans profil reçoit toutes les sociétés, signalé
   dans les écarts ;
3. **services** : **un service par groupe AI00F** (AGROUP), tous ses membres au niveau *membre*. Ses droits sont
   calculés par la table de traduction « droit du catalogue ↔ programme + option » (la même que la position
   `Ancien`, § 5.6) : **un programme sans ligne PRT000P1 donne tous ses droits** (aujourd'hui « pas de ligne » =
   permis), sauf les droits à refus par défaut (`DOS901`, `PRTENTRA`). Les mêmes services sont affectés sur chaque
   société autorisée (PRT000P1 n'a pas de société) ;
4. **exceptions** : une ligne personnelle **remplace** celle du groupe, elle ne s'y ajoute pas ; les exceptions
   sont donc la différence, en plus et en moins, entre les deux lignes ;
5. **portée** : ILIMIT = 'O' → réglage « mes dossiers » et code représentant RREPR sur la société ; sinon réglage
   « tous les dossiers ». Personne ne change de niveau à la reprise ; chefs de service et direction sont désignés
   ensuite par l'administrateur. Le drapeau « membres limités » d'un service repris est mis si la majorité de ses
   membres est limitée ; *(proposition)*
6. **tablettes** : `AUTO_*` → droits ; PRT010 → droits de facturation électronique quand le module web existera ;
7. **correspondances Microsoft** `PRTENTU` → utilisateur.

La reprise produit un **rapport d'écarts** par utilisateur et par société : il compare, droit par droit, la réponse
de la position `Ancien` et celle de la position `Nouveau`. Tout écart est listé (droit perdu, droit gagné,
ambiguïté). L'interrupteur n'est pas basculé tant que le rapport n'est pas vide ou chaque écart accepté.

**Nouveau → ancien** : par défaut, **rien**. La bascule abandonne l'existant (David, réponse 3) : après elle,
PRT000P1, `STEssss`, USERS_TAB et les données de fiche d'AI00F ne sont plus tenus à jour, et les terminaux PHP
d'atelier sont remplacés par l'atelier du web (ce qui permet de quitter le MD5). Comme certains projets WinDev
peuvent tourner encore chez un client, un **script à la demande**, lancé par Axilog, régénère depuis le nouveau
modèle les lignes PRT000P1 des programmes de la table de traduction et les `STEssss` ; il ne touche à aucune autre
ligne (programmes 5250 ou WinDev absents du web). Il n'est écrit que si l'inventaire du § 7 montre qu'un client en
a besoin. *(proposition pour la forme)*

**Tablettes (David, 09/12/2026)** : elles basculent en même temps que le reste, et il n'y a **pas de double maintenance
avec USERS_TAB** : après la bascule, rien n'y est réécrit. L'accès aux tablettes par les terminaux PHP **peut être gardé
en secours** si besoin ; il lit alors USERS_TAB tel qu'il était le jour de la bascule (comptes, mots de passe et droits
figés : un opérateur créé ou désactivé ensuite dans NetPrint ne l'est pas côté PHP).

### 5.10 La bascule : fusionner éteint, puis un seul interrupteur
Réglage `Droits:Modele` : `Ancien` (défaut jusqu'au nettoyage) ou `Nouveau` ; valeur inconnue = refus de démarrer.

1. **Service unique et catalogue**, interrupteur sur `Ancien`. Rien ne change pour les utilisateurs.
2. **Conversion des modules**, une demande de fusion par module, par son développeur : déclaration des droits avec
   leur traduction, contrôles remplacés par `IDroits`, refus unifié. Le comportement des droits reste identique ;
   seuls changent le signal de refus (403 / « Accès refusé ») et le message. Un test d'architecture, étendu à
   chaque module converti, y interdit toute lecture directe de PRT000P1, de B000F pour la limitation et d'USERS_TAB
   pour les droits.
3. **Modèle neuf, espace Administration, reprise et rapport d'écarts.** Essayés sur NP11F sans que le nouveau modèle
   décide de quoi que ce soit.
4. **Moyens de connexion** rattachés à l'utilisateur ; revérification étendue aux trois modes.
5. **Bascule, par client** (David, réponse 6) : Axilog joue la reprise à l'avance, fait valider le rapport d'écarts,
   garde une copie de PRT000P1, AI00F et USERS_TAB, puis passe le réglage sur `Nouveau` et redémarre. **Retour
   arrière** : remettre le réglage sur `Ancien` (les changements faits entre-temps dans la nouvelle administration
   ne s'appliquent alors plus).
6. **Nettoyage**, quand tous les clients sont basculés : suppression de la position `Ancien`, de la traduction et
   des anciens services ; le test d'architecture interdit alors toute lecture des anciennes tables de droits hors
   de la reprise et de la vérification du mot de passe IBM i.

**Garde-fous contre la cohabitation** (crainte de David) : avertissement dans le journal à chaque démarrage en
position `Ancien` ; nettoyage inscrit dans `docs/suivi-prod/a-faire/commun.md` avec une date butoir fixée à la
première bascule ; aucune fonction nouvelle n'est développée pour la position `Ancien` (niveaux, portée réglable,
accès restreint, droits MCP, sociétés des tablettes n'existent qu'en `Nouveau`).

**Critères** : avant l'étape 5 chez un client, rapport d'écarts de ce client vide ou accepté. Avant la première
bascule : sur NP11F, parcours Playwright verts dans les deux positions, avec en `Nouveau` un membre, un chef de
service, un accès restreint et un opérateur tablette.

### 5.11 MCP
Les familles d'outils MCP sont des droits du catalogue (un droit de lecture et, pour les familles qui écrivent,
un droit d'écriture : « MCP : devis, lecture », « MCP : devis, écriture »…), donnés par les services comme les
autres. Il n'y aura **jamais** de lignes `MCP*` dans PRT000P1 (décision du 08/12) : les droits MCP par utilisateur
n'existent qu'en position `Nouveau`. Pour que la règle de calcul ne soit pas écrite deux fois (C# et SQL), le web
tient à jour une table des **droits résultants** par utilisateur et société, recalculée à chaque changement
d'administration ; le serveur PHP la lit, en lecture seule. Son plan est écrit après ce chantier ; d'ici là il garde son
jeton actuel.

**Partie NetPrint, faite le 09/12/2026 (accord de David)** : neuf droits `mcp.*` au catalogue (`DroitsMcp` du Noyau : une
lecture par famille, une écriture pour les devis et pour les commandes), de forme `SeulementNouveau` (refusés à tous en
position `Ancien`, donnés à personne par la reprise) ; ils se règlent dans l'écran des services et en exception
personnelle. Table des droits résultants : `DRTRES` (utilisateur, société, code du droit), limitée aux droits `mcp.*`,
recalculée dans la transaction de chaque écriture d'administration et de la reprise ; pas de ligne = refusé ; tenue vide
tant que l'interrupteur est sur `Ancien`. Découpage lecture / écriture par famille et droits par société (sociétés
autorisées de l'utilisateur) confirmés par David le 09/12/2026 : `lister_societes` ne rend que ses sociétés. **Reste, côté
serveur PHP (dépôt `mcp-netprint`, projet à part)** : vérifier le jeton Microsoft, retrouver l'utilisateur
(`PRTENTU` → `DRTPRE`), lire `DRTUTI.UACTIF`, `DRTPRE` (sociétés) et `DRTRES` (droits), tenir la table outil → droit et
refuser par défaut.

### 5.12 Sécurité
- Tables du modèle protégées comme `PRTENT*` : `*PUBLIC *EXCLUDE`, écriture par le seul compte de service,
  journalisées ; chaque changement tracé (qui, quand, avant / après) dans la même transaction.
- Le droit « gérer les utilisateurs » sur toutes les sociétés vaut droit d'administrateur complet (il permet de se
  donner n'importe quel droit) : à donner à très peu de personnes, tracé, visible dans le journal.
- Ferme les trous relevés en annexe A : modules sans contrôle de service, recherche globale non filtrée, page du
  journal accessible par son adresse, lecture en échec = accès, tablettes sans contrôle de société, mot de passe
  MD5, sessions IBM i et tablette jamais revérifiées.

## 6. Décisions

| Sujet | Décision | Par |
|---|---|---|
| Administration | un seul espace dans NetPrint.Web, chantier à part entière | David |
| Modèle | neuf, débarrassé de l'ancien NetPrint, scripts de passage | David |
| Passage | bascule d'un coup, préparée éteinte derrière un interrupteur, par client | David (08/12) |
| Utilisateurs | une seule liste, bureau et atelier ; un opérateur n'a pas forcément de compte Microsoft | David |
| Plusieurs profils | un seul utilisateur, avec un code par société | David (réponse 4) |
| Droits | par service, avec chefs de service et direction | David |
| Portée | donnée par le niveau, réglable par utilisateur et par société | David (réponse 1) |
| Chef de service | voit toutes les données commerciales de la société **et** a des actions en plus | David (réponse 2) |
| Accès restreint | quelques fonctions choisies, sans reprendre le menu personnalisé | David (idée), proposition (forme) |
| Contenu des services | modèles types Axilog, adaptables par le client | David |
| Copie d'utilisateur, droits d'équipe | oui ; équipe = service, pas de sous-équipes | David |
| Services et administration | services communs au serveur ; droit d'administration par société | David (réponse 5) |
| Après la bascule | l'existant est abandonné ; un script à la demande si un projet WinDev tourne encore | David (réponse 3) |
| Jour de la bascule | reprise jouée avant par Axilog, rapport validé, copie des anciennes tables | David (réponse 6) |
| MCP | droits du nouveau modèle ; pas de lignes `MCP*` dans PRT000P1 ; partie NetPrint (catalogue, table `DRTRES`) dans ce chantier, serveur PHP à part (09/12) | David |
| Super-administrateur | le profil `NP11`, livré avec NetPrint, est le premier utilisateur d'une nouvelle installation et administre toutes les sociétés (services et autorisations), par règle (09/12) | David |
| Tablettes à la bascule | basculent avec le reste ; pas de double maintenance de USERS_TAB ; accès PHP gardé en secours si besoin (09/12) | David |
| Connexion Microsoft en cours | fusionnée telle quelle (mode `IbmI` par défaut) ; rattachée à l'utilisateur à l'étape 4 | proposition |

## 7. Points ouverts
- **Inventaire, client par client, des projets WinDev et des programmes RPG qui lisent encore les droits** après la
  bascule (PRT000P1, AI00F, USERS_TAB) : il dit si le script nouveau → ancien est à écrire et pour qui. À faire
  avec David avant l'étape 5.
- ~~**Terminaux PHP d'atelier**~~ : tranché par David le 09/12/2026 (voir § 5.9, « Tablettes »).
- **Reprise forcée (David, 10/12/2026)** : « un bouton forçage qui permet de faire la reprise quand même en avertissant que
  certains nouveaux droits ajoutés seront supprimés ». La reprise fermée (droits administrés dans NetPrint, ou position
  `Nouveau`) s'écrit donc encore, forcée, après un avertissement chiffré ; détail dans droits.md, § 7.
- **Date butoir du nettoyage** : fixée à la première bascule.

## 8. Laissé au builder
Noms des tables et des classes, forme exacte du cache, mise en page des écrans, découpage fin du catalogue par
module (à partir de l'annexe A, avec chaque développeur), format du rapport d'écarts, comparaison d'un service
renommé avec son modèle type, blocage d'un accès tablette après des échecs répétés, place de la règle SQL du test
d'architecture pour B000F (colonne ILIMIT).

---

## Annexe A — Inventaire des contrôles de droits du web au 08/12/2026

Relevé complet fait sur `main` + branche Entra. Chiffres arrondis.

**Sources lues aujourd'hui**
- PRT000P1 : **9 lecteurs SQL différents** (Noyau `DroitsProgrammesDb2`, `DroitsSocietesDb2`, `ArticlesDb2` ;
  Facturation `DroitsFacturationDb2` ; Logistique `OprDb2` ; Ventes `ConsultationCommandesDb2`, `ProduitsDb2`,
  `ComplementsDevisDb2` ; Production `SaisieEnteteDossierDb2`). Sept cherchent la ligne du groupe par `AGROUP = ?`
  seul et peuvent tomber sur la ligne personnelle d'un membre. Règles communes : pas de ligne = permis (sauf
  `DOS901` et `PRTENTRA`) ; la ligne personnelle remplace celle du groupe ; pas de société dans la clé.
- B000F (IPROF, ILIMIT, RREPR) : représentant limité, **même SQL recopié 5 fois** (Tiers, Commandes, Devis, BL,
  Factures), ≈ 120 points d'appel.
- USERS_TAB : 13 droits `AUTO_*`, dont 3 ne protègent rien (`AUTO_DESTOCK`, `AUTO_RECEPDESTOCK`, `AUTO_INVENTAIRE`).
- AI00F : existence du profil, groupe, initiales, fabricant, mails, nom. Aucun indicateur d'administrateur.
- PRT010 (facturation électronique), PRTMENP1 et les autres tables PRT* de droits : **aucune lecture** dans le web.
- Configuration : `Journal:Profils` (liste vide = tout le monde).

**Programmes PRT000P1 utilisés (35 + `STEssss`)**

| Module | Masquage du module (Total) | Contrôles dans les services |
|---|---|---|
| Devis | DEV100, PCCONSDEVI | DEV100 : Total, Création, Modification, Visualisation, Édition (14 points) ; PCDOCUMENT |
| Commandes, EDI | DOS500, DOSMEN ; PCTABBORDE | DOS500C : Création, Modification, Suppression, Édition, **Total ignoré** (22) ; DOS901 forçage de l'encours, refus par défaut (4) |
| Disponibilité, Articles, Produits, Proformas | PCNAVIG ; PCCONSART ; MOD500 ; PCPROFORMA | SPF010 et MOD500 : Modification, Suppression ; rien pour Disponibilité et Proformas |
| Clients | aucun | aucun |
| Facturation | PCCONSFACT, FAC080 | FAC040, FAC150, FAC200, FAC210 (MAJ), FAC400, PCFACAUTO (15) ; consultation sans contrôle |
| Logistique | PCCONSBL, EXP010 ; PCLIVREFF ; OPR100 ; Pré-BL : aucun | OPR100 : Création, Modification, Suppression, Édition (15) ; BL et Livraisons sans contrôle |
| Production | DOSMEN | DOS500C : Création, Modification, Édition, **Total appliqué** (36) ; STO100 réservations (4) |
| Sorties de fabrication | DOS600 | aucun |
| Atelier | (USERS_TAB) | 10 droits `AUTO_*` utiles (25 points) |
| Administration Entra | — | PRTENTRA, refus par défaut ; `MCP*` affichés seulement |

**Incohérences à ne pas reprendre dans le nouveau modèle** (la position `Ancien` les reproduit telles quelles)
- Le programme qui masque un module n'est pas celui qui autorise ses actions (Commandes, Production, Facturation,
  Pré-BL).
- Options à sens variable : FAC200 / FAC400 « édition » lisent Total ; solder une commande = Création ; clôturer un
  produit = Suppression ; options Calcul, 9 et 10 jamais lues ; Création de MOD500 / SPF010 lue et inutilisée.
- Cinq façons de refuser (`RegleMetierException`, `AccesRefuseException`, `InvalidOperationException`,
  `UnauthorizedAccessException`, null → 404) ; une API choisit 403 ou 404 d'après le texte du message.

**Trous à fermer**
- Modules sans contrôle de service : Disponibilité, Proformas, BL, Livraisons, Sorties de fabrication ; Clients,
  Événements (droit d'écriture décidé par l'écran) et paramétrage des offres sans aucun droit.
- Recherche globale : interroge tous les modules, y compris ceux interdits à l'utilisateur.
- `/journal` : seule l'entrée du menu est masquée.
- `ModulesAutorises` : en cas d'erreur de lecture, les modules sont affichés ; résultat gardé pour tout le circuit.
- Tablettes : ni droit de société, ni lien avec AI00F ; mots de passe en MD5.
- Sessions IBM i et tablette : jamais revérifiées (une désactivation n'a d'effet qu'à la session suivante).
- Adresses `api/ventes/tiers|produits|articles` rattachées par défaut au module Devis : interdire Devis les coupe.
- Changement de société d'une session IBM i : ne revérifie pas AI00F.
