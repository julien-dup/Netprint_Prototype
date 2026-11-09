# Lot D1 : colonnes de ventilation A à O toujours saisissables (décomposition)

*09/11/2026. Origine : recette du devis 14119/0/1 (société 55). Dans l'écran actuel, la décomposition affiche les colonnes A à L (valeur + %) même sans légende ; dans le prototype, elles n'apparaissaient que pour les chapitres de la légende, donc aucune sur ce devis.*

## Décisions de Julien

- Les 15 chapitres A à O sont **toujours affichés**, avec une colonne Valeur et une colonne % chacun. L'en-tête montre la lettre, plus le titre si la légende nomme le chapitre.
- **Saisie libre** : une valeur de 1 à 99 est acceptée dans n'importe quel chapitre, même si la légende ne la définit pas. La légende est facultative et sert seulement à nommer les chapitres et leurs valeurs (ÉCART : le WinDev refusait avec « La valeur n'existe pas dans la légende »).
- Pas de ligne de total par chapitre.
- Les écarts de valeurs relevés par la recette (transport 478,31 / 158,00, caisses et palettes, coûts papier et acétate) sont **reportés** : ils ne sont pas traités ici.

## Modifications

- `Ecrans/Devis/FenetreDecomposition.razor` : boucles d'en-tête et de lignes sur `LimitesDecomposition.Chapitres` ; `EnteteChapitre`, `Defini`, `ListeDe` (liste de choix seulement pour un chapitre de la légende qui a des valeurs) ; infobulle « non nommé dans la légende » ; à la fermeture de la légende, les chapitres situés au-delà de l'ancienne légende gardent leur lettre (avant : remis à zéro).
- `Services/DecompositionDevisService.cs` : `ControlerVentilation` contrôle les 15 chapitres, sans le contrôle « valeur dans la légende » ; `ControlerLegende` ignore un chapitre intermédiaire vide (sans titre ni valeur), avec la nouvelle méthode `EstVide`.
- `Donnees/DecompositionDevisDb2.cs` : un chapitre vide n'est pas écrit dans D50007.
- Tests : `tests/NetPrint.Modules.Ventes.Tests/Decomposition/DecompositionColonnesD1Tests.cs` (5 tests).

Les autres contrôles sont inchangés : % obligatoire si la ligne est ventilée sur plusieurs chapitres, somme des % = 100, au moins une valeur par ligne.
