# Production

Le module **Production** gère les **dossiers de fabrication** : les OF (type 2) et les commandes simples (type 1).
Les commandes de négoce et de produit fini ont leur liste dans [Ventes](ventes.md#commandes-clients).

Il remplace DOS500 / DOS510 et leurs chapitres (5250), et les blocs « OF » et « Cdes simples » de HistoriqueDossiers
(WinDev).

Entrée à l'accueil : domaine **Fabrication** → **Dossiers de fabrication**.

## Trouver un dossier

Critères, puis **Chargement** ; une ligne par dossier. Double-clic pour ouvrir sa fiche.

## Ouvrir les OF demandés

Le lancement en fabrication d'une commande (dans Ventes) crée des **demandes d'OF**. L'écran **OF à ouvrir** les
liste ; pour chacune, on choisit d'où reprendre le détail technique :

- le **devis** de la demande (proposé en premier) ;
- un **dossier précédent** ;
- le **dernier dossier du modèle** ;
- la **fiche produit**, avec un devis facultatif pour les gâches.

Un dossier peut aussi être créé par **copie** ou **renouvellement** d'un autre, ou **sans source**.

## La fiche du dossier

Un **onglet par chapitre**, dans l'ordre paramétré pour la société. Chaque chapitre se consulte et se saisit dans son
onglet.

| Chapitre | Contenu |
| --- | --- |
| En-tête | client, dates, enseigne, catégorie (certaines zones ne se modifient pas, comme dans DOS500) |
| Éléments | papier, sorte, grammage, formats, machine, poses, couleurs, gâches ; tours, mètres et quantités de papier recalculés à l'enregistrement |
| Matières | matières et fournisseurs, lignes de texte |
| Sous-traitances | fournisseur, opération, quantité |
| Texte libre | lignes de 74 caractères ; proposé depuis le texte du devis ou le canevas si le dossier n'en a pas |
| Texte technique | 8 lignes, et où les imprimer (ARC, BL, facture) |
| Données de fabrication | emballage, foliotage, variables de la nature du dossier |
| Articles à fabriquer | lien article ↔ OF ↔ commande, quantités, dépôt de destination |
| Répartition | articles par planche : poses, forme, process ; feuilles et exemplaires calculés |
| Réservations | réservations de stock du papier et des matières |
| Outillage, maquettes, BAT | outillage par article, maquettes envoyées, cycles du bon à tirer |

Un dossier **soldé** se consulte sans pouvoir être modifié. Un dossier ouvert par un autre utilisateur est verrouillé
pendant sa saisie.

## L'ARC d'un dossier

Pour un dossier de fabrication simple : texte généré depuis les canevas, retouchable ligne par ligne, puis enregistré ;
aperçu PDF et envoi par e-mail.

## Éditions

Depuis la fiche : les éditions du dossier (dossier de fabrication, répartition) en PDF.

!!! note "À compléter"
    Le plan de livraison, la gamme Direct Planning et le flux PAO viendront plus tard. Les pas à pas détaillés seront
    ajoutés au fil de la recette.
