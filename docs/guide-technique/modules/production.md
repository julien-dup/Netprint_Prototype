# Production

!!! note "Partie en cours de rédaction"
    La partie « Production » du guide technique suivra le même modèle que le [Portail](../portail/demarrage.md) :
    rôle du module et ce qu'il remplace, carte des écrans / services / données / tables, fil rouge sur un écran,
    contrats exposés aux autres modules, particularités. En attendant, les pages ci-dessous (analyses et fiches de
    rétro-documentation) décrivent le fonctionnement attendu.

| | |
| --- | --- |
| Projet | `src/Modules/NetPrint.Modules.Production` (et `NetPrint.Modules.Production.Contrats`) |
| Périmètre | Dossiers de fabrication (OF, commandes simples), chapitres DOS5xx, répartition, réservations, ARC |
| Particularités | un écran par chapitre du dossier, imposition reprise du moteur de devis (par le contrat `IImpositionElements` des Ventes) |
| Fil rouge prévu | Ouverture d'un OF depuis un devis, puis saisie des éléments |

Ce qui a été fait, et ce qui reste à faire, est dans l'onglet **Suivi de prod**
([journal](../../suivi-prod/journal/production.md), [reste à faire](../../suivi-prod/a-faire/production.md)).
L'usage des écrans est dans le [guide utilisateur](../../guide-utilisateur/production.md).
