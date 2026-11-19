# Logistique

!!! note "Partie en cours de rédaction"
    La partie « Logistique » du guide technique suivra le même modèle que le [Portail](../portail/demarrage.md) :
    rôle du module et ce qu'il remplace, carte des écrans / services / données / tables, fil rouge sur un écran,
    contrats exposés aux autres modules, particularités. En attendant, les pages ci-dessous (analyses et fiches de
    rétro-documentation) décrivent le fonctionnement attendu.

| | |
| --- | --- |
| Projet | `src/Modules/NetPrint.Modules.Logistique` (et `NetPrint.Modules.Logistique.Contrats`) |
| Périmètre | BL, retours, livraisons à effectuer, OPR, pré-BL palettes |
| Particularités | écritures de stock et de BL dans les mêmes tables que le RPG (EXP009 / EXP010…), éditions PDF des BL, envoi groupé |
| Fil rouge prévu | Création d'un BL depuis les livraisons à effectuer |

Ce qui a été fait, et ce qui reste à faire, est dans l'onglet **Suivi de prod**
([journal](../../suivi-prod/journal/logistique.md), [reste à faire](../../suivi-prod/a-faire/logistique.md)).
L'usage des écrans est dans le [guide utilisateur](../../guide-utilisateur/logistique.md).
