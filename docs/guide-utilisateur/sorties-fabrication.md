# Sorties de fabrication

Déclarer ce qui sort de fabrication d'un OF : la quantité produite, sa date et, pour un article géré en stock, le dépôt (et
l'emplacement) où elle entre. C'est l'écran qui remplace DOS600 et l'application SortiesFabrication.

On le trouve dans le domaine **Fabrication** (menu « Sorties de fabrication »), et sur les **tablettes de l'atelier**.

## Sur la tablette de l'atelier

1. Ouvrir l'adresse donnée par votre responsable (elle se termine par `/atelier?societe=…`).
2. Se connecter avec **son profil et son mot de passe** (ceux de NetPrint). La tablette reste connectée : pour passer la main,
   toucher **Changer d'opérateur**.
3. La tablette ne donne accès qu'aux sorties de fabrication : la modification d'une sortie se fait au bureau.

## Saisir les sorties d'un OF

1. Taper le **n° de l'OF** et sa **clé**, puis **Charger**, ou le chercher avec le bouton **⋯** à côté du n° (par n°, client,
   article, type ; un clic sur la ligne charge l'OF). « Avec les articles soldés » montre aussi les articles déjà soldés.
   La zone **Article** n'affiche que les articles dont le code commence par ce qui est tapé ; son bouton **⋯** choisit les
   articles de l'OF à afficher (OF chargé) ou cherche les OF de cet article. **Effacer** (la gomme) vide l'OF et les critères.
   L'**Action** est « Saisie » ; la modification des sorties et la modification SSCC viendront ensuite.
2. Selon l'OF :
   - **fabrication client** : la date, la quantité, « Définitif » si c'est la dernière sortie (sinon partielle), une observation ;
   - **mise en stock** : une ligne par article à fabriquer, avec les mêmes colonnes que la ligne « valeurs pour tous », avec ce qui reste à fabriquer. Pour chaque article à déclarer :
     la date, la quantité, le dépôt (proposé) et l'emplacement si le stock en a. Une même production peut être répartie
     sur plusieurs dépôts ou emplacements : un article stocké a **cinq lignes de répartition** affichées d'emblée (dépôt et
     emplacement proposés) ; seules celles qui ont une quantité sont enregistrées, ✕ vide une ligne. « Solder l'article » le
     clôt même s'il en reste.
3. **Enregistrer** (puis un autre OF) ou **Enregistrer et recharger** (on reste sur l'OF, relu). Un article laissé sans quantité n'est pas enregistré. En cas d'erreur, rien n'est enregistré : les zones à
   corriger sont signalées sous chaque article.

Selon les paramètres de la société :

- **Production déclarée** (pointage de l'atelier) : si la quantité saisie d'un article dépasse ce qui a été pointé, ou est en
  dessous du pointé moins la tolérance, NetPrint le signale avant d'enregistrer ; **Enregistrer quand même** force la saisie.
- **Surplus** : si ce qui entre au dépôt principal dépasse ce qui est affecté à la commande servie, NetPrint propose de répartir
  entre le dépôt principal et le dépôt de surplus. **Appliquer cette ventilation** remplace les répartitions de l'article (on
  peut encore les modifier), puis **Enregistrer** de nouveau.

- **Caisses** : si la société sort automatiquement les caisses d'emballage, chaque sortie de fabrication sort aussi les caisses
  de l'article (sur la réservation de l'OF). Si ce n'est pas possible (article sans code caisse ou sans emballage par, mois de
  stock fermé, stock de caisses insuffisant), la sortie de fabrication est enregistrée quand même et un message dit quelles
  caisses ne sont pas sorties : à faire à la main.

Au bureau, après l'enregistrement, des boutons enchaînent sur la **saisie d'un BL** (OF de fabrication client, ou commandes
servies par un OF de mise en stock), la **saisie d'une facture** (fabrication client) et la **fiche du dossier**.

Aides (comme la ligne du haut de l'ancienne application) :

- **Valeurs pour tous** : date, quantité, dépôt, emplacement, emballage par, poids, observation, puis **Appliquer** : chaque
  valeur va dans les zones vides des articles (le dépôt et l'emplacement dans les répartitions qui ont une quantité) ;
- **Ignorer** (par article, ou **Ignorer tous**) : l'article n'est pas enregistré ; **Solder tous** coche « Solder » partout ;
- **Tout remplir** met le reste à fabriquer dans la première quantité vide de chaque article ;
- **Vider** : dates, quantités, dépôts ou emplacements de tous les articles.

## Modifier des sorties (au bureau)

Choisir l'**Action « Modification »**, puis charger l'OF (de mise en stock). Chaque article montre ses sorties déjà faites,
une par ligne : on peut changer la date, la quantité, le dépôt, l'emplacement, l'emballage par, le poids et l'observation,
ou mettre la quantité à **0 pour supprimer** la sortie. Une sortie d'un mois de stock déjà clos est en lecture seule.
**Enregistrer les modifications** : le stock, le déjà fabriqué de l'article et, s'il y en a, les caisses sont corrigés. Une
modification qui rendrait le stock négatif est refusée. Sur la tablette, seule la saisie est possible.

## Annuler une unité ou changer sa quantité (SSCC, au bureau)

Choisir l'**Action « Modification SSCC »**, puis charger l'OF : la liste montre les unités (palettes, cartons) déclarées sur ses
sorties. Pour une unité **fabriquée ou en stock**, cocher **Annuler** l'enlève de la sortie de fabrication (stock, déjà
fabriqué, transferts) ; pour une unité **à quantité variable**, on peut aussi corriger sa quantité. **Enregistrer** : NetPrint
vérifie d'abord que l'unité n'a pas eu d'autres mouvements que ses transferts et que l'annulation ne rend aucun stock négatif.

## Ce qui est contrôlé

- L'OF existe, n'est pas soldé ni sous-traité. Un OF dont des articles sont suivis par unités (SSCC) se déclare avec
  l'application des unités.
- La date n'est pas dans le futur, et pour un article en stock elle est dans le mois de stock ouvert.
- Pas d'inventaire en cours sur l'article ; le dépôt et l'emplacement existent ; un lot bloqué par la qualité ne peut entrer
  que dans un dépôt de quarantaine.
- Fabrication client : le total fabriqué ne dépasse pas la quantité commandée plus la tolérance.
- Si quelqu'un a déclaré une sortie sur le même OF entre-temps, l'enregistrement est refusé : recharger l'OF.
- Si le prix d'entrée en stock calculé pour un article est trop grand, il est enregistré à 0 : l'écran le signale avant
  d'enregistrer, et il faut confirmer par **Enregistrer quand même**.
