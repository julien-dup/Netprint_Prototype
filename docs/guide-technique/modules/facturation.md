# Facturation

!!! note "Partie en cours de rédaction"
    La partie « Facturation » du guide technique suivra le même modèle que le [Portail](../portail/demarrage.md) :
    rôle du module et ce qu'il remplace, carte des écrans / services / données / tables, fil rouge sur un écran,
    contrats exposés aux autres modules, particularités. En attendant, les pages ci-dessous (analyses et fiches de
    rétro-documentation) décrivent le fonctionnement attendu.

| | |
| --- | --- |
| Projet | `src/Modules/NetPrint.Modules.Facturation` (et `NetPrint.Modules.Facturation.Contrats`) |
| Périmètre | Factures et avoirs, facturation automatique, envoi, comptabilisation |
| Particularités | simulation sans écriture avant génération, comptabilisation Sage et inter-sociétés comparée à la production |
| Fil rouge prévu | Facturation automatique : simulation puis génération |

Ce qui a été fait, et ce qui reste à faire, est dans l'onglet **Suivi de prod**
([journal](../../suivi-prod/journal/facturation.md), [reste à faire](../../suivi-prod/a-faire/facturation.md)).
L'usage des écrans est dans le [guide utilisateur](../../guide-utilisateur/facturation.md).
