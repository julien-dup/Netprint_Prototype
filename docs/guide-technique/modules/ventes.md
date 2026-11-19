# Ventes

!!! note "Partie en cours de rédaction"
    La partie « Ventes » du guide technique suivra le même modèle que le [Portail](../portail/demarrage.md) :
    rôle du module et ce qu'il remplace, carte des écrans / services / données / tables, fil rouge sur un écran,
    contrats exposés aux autres modules, particularités. En attendant, les pages ci-dessous (analyses et fiches de
    rétro-documentation) décrivent le fonctionnement attendu.

| | |
| --- | --- |
| Projet | `src/Modules/NetPrint.Modules.Ventes` (et `NetPrint.Modules.Ventes.Contrats`) |
| Périmètre | Devis, commandes clients, clients, articles, produits, proformas, disponibilité, offres de prix |
| Particularités | le plus gros module (pilote) : moteur de calcul porté de DEV100, saisie des devis à onglets, offres DOCX, import Excel des commandes |
| Fil rouge prévu | Consultation des devis (le [fil rouge](../fondations/fil-rouge-recherche-devis.md) des Fondations), saisie d'un devis et enregistrement (verrou PRTLCK) |

Ce qui a été fait, et ce qui reste à faire, est dans l'onglet **Suivi de prod**
([journal](../../suivi-prod/journal/ventes.md), [reste à faire](../../suivi-prod/a-faire/ventes.md)).
L'usage des écrans est dans le [guide utilisateur](../../guide-utilisateur/ventes.md).
