<!-- Fiche pas à pas générée par les parcours Playwright (tests/NetPrint.Parcours/Guide) : ne pas la modifier à la main, rejouer les parcours avec NETPRINT_PARCOURS_GUIDE=1. -->

# Trouver un devis et imprimer son récapitulatif

Retrouver les devis d'un client, ouvrir le détail de l'un d'eux et imprimer son récapitulatif en PDF.

## 1. Ouvrir l'écran des devis

À l'accueil, domaine **Ventes**, entrée **Devis**. L'écran s'ouvre sur les critères de recherche : rien n'est chargé tant qu'on n'a pas lancé de recherche.

![Étape 1](../images/devis-trouver-imprimer-1.png)

## 2. Saisir le client

Dans **Client**, le compte général puis le compte client (ici 411029 / 1). Le bouton **…** cherche le client par son nom. On peut aussi chercher par n° de devis, désignation, dates, représentant…

![Étape 2](../images/devis-trouver-imprimer-2.png)

## 3. Lancer la recherche

Cliquer sur **🔍 Rechercher** (ou appuyer sur Entrée).

![Étape 3](../images/devis-trouver-imprimer-3.png)

## 4. Choisir le devis

Les devis s'affichent, les plus récents d'abord. Un clic sélectionne le devis (ligne en bleu), puis **🔎 Détail du devis**, ou directement un double-clic sur la ligne. Le clic droit sur la ligne propose les mêmes actions.

![Étape 4](../images/devis-trouver-imprimer-4.png)

## 5. Lire le détail

Le détail du devis s'ouvre. **Par atelier** / **Par élément** change la présentation ; les onglets donnent les ateliers (sections, opérations, sous-totaux), le papier, les matières, la sous-traitance, le transport et les frais annexes.

![Étape 5](../images/devis-trouver-imprimer-5.png)

## 6. Imprimer le récapitulatif

**🖨 Récapitulatif** ouvre le récapitulatif PDF du devis dans un nouvel onglet du navigateur, d'où on l'imprime ou l'enregistre.

![Étape 6](../images/devis-trouver-imprimer-6.png)

## À savoir

- **← Liste des devis** ramène à la liste, avec les mêmes critères et le même devis sélectionné.
- Un représentant limité ne voit que ses propres devis, quels que soient les critères.
- Le récapitulatif peut aussi s'imprimer depuis la liste, sans ouvrir le détail (bouton de la barre ou clic droit).
