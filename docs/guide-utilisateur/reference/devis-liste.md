<!-- Fiche de référence générée par les parcours Playwright (tests/NetPrint.Parcours/Guide) : ne pas la modifier à la main, rejouer les parcours avec NETPRINT_PARCOURS_GUIDE=1. -->

# Liste des devis

Écran d'entrée **Devis** du domaine Ventes : chercher les devis, puis ouvrir leur détail, leur saisie ou leurs compléments (documents, échec, tags, tableaux du calcul, récapitulatif PDF).

![Liste des devis](../images/reference-devis-liste.png)

## Barre d'outils

| Bouton | Ce qu'il fait |
| --- | --- |
| **＋ Nouveau devis** | Créer un nouveau devis |
| **✏️ Saisie…** | Modifier, nouvelle version, copier ou renouveler le devis sélectionné |
| **🔎 Détail du devis** | Détail du devis sélectionné (double-clic) |
| **📎 Documents** | Documents du devis sélectionné |
| **✖ Échec** | Saisie de l'échec du devis sélectionné |
| **🏷 Tags** | Tags du devis sélectionné |
| **💶 Tableau des prix** | Tableau des prix du devis sélectionné (toutes les quantités) |
| **Σ Sous-totaux** | Récapitulatif des sous-totaux du devis sélectionné |
| **🧮 Coefficients** | Tableau des coefficients du devis sélectionné |
| **📝 Texte libre** | Texte libre du devis sélectionné |
| **🖨 Récapitulatif** | Récapitulatif PDF du devis sélectionné (s'ouvre dans un nouvel onglet) |
| **⚙ Paramètres** | Valeurs par défaut et paramétrage du module |

## Critères et zones

| Zone | Saisie | Explication |
| --- | --- | --- |
| **N° devis** | nombre |  |
| **Client** | nombre (Compte général) ; nombre (Compte client (auxiliaire)) ; … recherche dans la liste (F4) | Un devis est fait soit pour un client (compte général + compte client), soit pour un prospect : un client potentiel qui n'a pas encore de compte. Les deux critères ne se combinent pas. |
| **Prospect** | nombre ; … recherche dans la liste (F4) |  |
| **Désignation** | texte (Un ou plusieurs mots) |  |
| **Date du** | date |  |
| **au** | date |  |
| **Représentant** | nombre ; … recherche dans la liste (F4) | Commercial en charge du devis. Si votre profil est limité à un représentant, vous ne voyez que ses devis, même sans saisir ce critère. |
| **Catégorie** | texte ; … recherche dans la liste (F4) |  |
| **Devis** | liste : Tous / Uniquement en cours / Uniquement en commande | En commande : un dossier de fabrication (OF) a été créé à partir de ce devis. En cours : il n'a pas encore été commandé. |
| **Type devis** | liste : Tous / Devis type / Devis client | Devis client : établi pour un client ou un prospect. Devis type : modèle réutilisable, sans client, qui sert de point de départ pour chiffrer rapidement un travail courant. |

### Commercial

| Zone | Saisie | Explication |
| --- | --- | --- |
| **Étude** | nombre | N° de l'étude d'imposition rattachée au devis : le placement des poses sur la feuille ou la bobine. |
| **Sous-catégorie** | texte ; … recherche dans la liste (F4) |  |
| **Fabricant** | texte ; … recherche dans la liste (F4) |  |
| **Norme** | texte ; … recherche dans la liste (F4) |  |
| **Quantité de** | nombre |  |
| **à** | nombre |  |
| **Nb éléments** | nombre |  |
| **Nb élément/ex** | nombre |  |
| **Modèle** | nombre | N° du modèle de devis : un canevas pré-paramétré, rangé dans une bibliothèque de modèles, qui permet de créer rapidement un nouveau devis. |
| **N° OF** | nombre ; … recherche dans la liste (F4) | OF : dossier de fabrication créé quand le devis a été commandé. OF précédent : dossier d'une fabrication antérieure du même travail (réimpression). |
| **N° OF préc.** | nombre ; … recherche dans la liste (F4) |  |
| **Réf. imprimé** | texte |  |
| **Motif échec** | texte ; … recherche dans la liste (F4) |  |
| **Échec du** | date |  |
| **au** | date |  |

### Formats

| Zone | Saisie | Explication |
| --- | --- | --- |
| **Format fini** | nombre ; nombre ; nombre |  |
| **Format ouvert** | nombre ; nombre |  |

### Papier

| Zone | Saisie | Explication |
| --- | --- | --- |
| **Papier** | nombre ; … recherche dans la liste (F4) |  |
| **Sorte** | texte ; … recherche dans la liste (F4) |  |
| **Sous-sorte** | texte ; … recherche dans la liste (F4) |  |
| **Grammage** | nombre |  |
| **Format papier** | nombre ; nombre |  |
| **Coloris** | texte ; … recherche dans la liste (F4) |  |
| **Épaisseur** | nombre ; liste : MM / /10 / µ |  |

### Fabrication

| Zone | Saisie | Explication |
| --- | --- | --- |
| **Machine tirage** | texte ; … recherche dans la liste (F4) |  |
| **Format tirage** | nombre ; nombre |  |
| **Nb poses** | nombre |  |
| **Outil étiquette/forme** | nombre |  |
| **Autre machine** | texte ; … recherche dans la liste (F4) |  |
| **Opération** | nombre ; … recherche dans la liste (F4) |  |
| **Matière** | nombre ; … recherche dans la liste (F4) |  |
| **Fournisseur STR** | nombre ; … recherche dans la liste (F4) | Opération confiée à un fournisseur extérieur (dorure, reliure…) au lieu d'être faite sur nos machines. Elle est identifiée par le couple fournisseur + opération. |
| **Opération STR** | nombre ; … recherche dans la liste (F4) |  |

## Colonnes de la liste

| Colonne | Explication |
| --- | --- |
| **Client/Prosp.** | Compte général et compte client, ou n° de prospect (client potentiel sans compte). |
| **Nom** |  |
| **Date** |  |
| **Qté devisée** | Nombre d'exemplaires chiffrés pour cette hypothèse. |
| **N° devis** | Une version retrace une évolution du devis (nouvelle demande du client). Une hypothèse chiffre le même devis pour une autre quantité (1 000, 3 000, 5 000 ex.) afin que le client choisisse. |
| **Désignation** |  |
| **Format fini** | Dimensions du produit livré, après coupe et pliage. |
| **Format ouvert** | Dimensions à plat, avant pliage. |
| **Nb élt** | Parties du produit chiffrées séparément : couverture, intérieur, rabat… |
| **Norme** |  |
| **Représentant** | Commercial en charge du devis. |
| **Fabricant** |  |
| **Contact** |  |
| **Profil** |  |
| **PV mini** | Prix de revient multiplié par le coefficient « PV mini » de la société : le prix plancher du devis. Exprimé dans l'unité de vente du devis (voir la bulle de la cellule). |
| **PV conseillé** | Prix de revient multiplié par le coefficient « PV conseillé » de la société. Exprimé dans l'unité de vente du devis (voir la bulle de la cellule). |
| **PV remis** | Prix réellement proposé au client, saisi par le commercial (ou dans la décomposition). C'est lui qui fait foi pour la valeur du devis. Exprimé dans l'unité de vente du devis (voir la bulle de la cellule). |
| **Date prix** | Date à laquelle les prix du devis ont été calculés. Depuis, les tarifs papier et les taux machines ont pu changer. |
| **Catégorie** | Premier niveau de classement du travail d'imprimerie. |
| **Sous-catégorie** | Deuxième niveau de classement, à l'intérieur de la catégorie. |
| **Modèle** | N° du modèle de devis (canevas pré-paramétré) d'où le devis a été créé. |
| **OF** | Dossier de fabrication créé quand le devis a été commandé. |
| **OF préc.** | Dossier d'une fabrication antérieure du même travail (réimpression). |
| **N° étude** | Étude d'imposition : le placement des poses sur la feuille ou la bobine. |
| **Date échec** | Date de clôture du devis perdu, saisie avec ✖ Échec. |
| **Échec** | Motif de perte du devis. L'échec vaut pour toutes les versions du n° de devis. |
| **Docs** | Nombre de documents joints au n° de devis (toutes versions). Double-clic sur la cellule pour les ouvrir. |
| **Valeur devis** | Montant total pour la quantité devisée = PV remis × quantité ÷ unité de vente (prix « le tout » : PV remis). Vide tant qu'aucun prix remis n'est saisi. Le détail du calcul est dans la bulle de la cellule. |
| **Réf. imprimé** |  |
| **Demandé le** | Date de la demande de prix du client. |

## Clic droit sur une ligne

- 🔎 Détail du devis
- ✏️ Saisie (modifier, version, copier, renouveler)…
- 💶 Tableau des prix
- 🧮 Tableau des coefficients
- Σ Récapitulatif des sous-totaux
- 📝 Texte libre
- 🖨 Récapitulatif du devis (PDF)
- 📄 Créer l'offre
- 👁 Aperçu de l'offre (PDF)
- 👁 Aperçu de l'offre sans logo
- ✉ Envoyer l'offre…
- ✉ Envoyer les offres du tiers…
- ✖ Saisie de l'échec
- 📎 Documents
- 🏷 Tags
- 📊 Exporter vers Excel

## Légende des couleurs

- Offre : Une offre a été éditée pour ce devis (ligne en bleu).
- En commande : Un dossier de fabrication (OF) a été créé à partir de ce devis (ligne en vert).
- Échec : Le devis a été perdu : motif et date de clôture saisis (ligne en rouge).

## Règles de la recherche

!!! note "Section écrite à la main"
    Le reste de la fiche est relevé dans l'écran ; ces règles viennent du service de consultation des devis.

- La recherche ne se lance que sur demande (bouton **🔍 Rechercher** ou Entrée) : rien n'est chargé à l'ouverture.
- Un représentant limité (fiche du représentant) ne voit que ses devis : un autre représentant saisi est refusé.
- **▾ Plus de critères** affiche les critères secondaires ; une étoile (`*`) signale des critères cachés déjà remplis.
- La liste se trie et se filtre par les en-têtes de colonnes ; clic droit sur la grille : **Exporter vers Excel**.

