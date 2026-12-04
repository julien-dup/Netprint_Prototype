# Les tests

Le prototype compte environ 1 560 méthodes de test. Elles tournent sur chaque poste (Visual Studio : *Test* →
*Explorateur de tests*, ou `dotnet test NetPrint_Prototype.slnx`) et automatiquement sur GitHub à chaque demande de
fusion (`.github/workflows/build.yml`). Une demande de fusion dont un test échoue n'est pas fusionnée.

!!! tip "WinDev"
    WinDev a des tests unitaires automatiques, peu utilisés en pratique. Ici, ils font partie du travail : un écran
    nouveau ou modifié arrive avec ses tests, et les tests remplacent une bonne partie des essais à la main.

## Les quatre sortes de tests

| Sorte | Vérifie | Base de données | Où |
| --- | --- | --- | --- |
| **Architecture** | les règles de la solution (dépendances, écrans sans SQL, ouverture DB2 par le Socle) | non | `tests/NetPrint.Architecture.Tests` |
| **Règles et services** | une règle métier, un calcul | non | `tests/NetPrint.Modules.Xxx.Tests` |
| **Données** (`[FactDb2]`) | une requête sur la vraie base de test | NP11F de test | idem |
| **Écrans** (bUnit) | le comportement d'un écran : boutons, messages, navigation | non | `tests/NetPrint.Modules.Xxx.Tests/Ecrans` |

## Lire un test

Un test est une méthode marquée `[Fact]`. Son nom dit ce qu'il vérifie, en français, avec des `_` :

```csharp
[Fact]
public void Sans_aucun_critere_la_recherche_est_refusee()
{
    var c = new CriteresDevis();                                                     // 1. préparer

    var ex = Assert.Throws<RegleMetierException>(() => ConsultationDevisService.Controler(c));   // 2. agir

    Assert.Equal("Vous devez renseigner au moins un critère.", ex.Message);          // 3. vérifier
}
```

*(exemple écrit pour ce guide, sur le modèle des tests du projet.)*

`[Theory]` est un test lancé plusieurs fois avec des données différentes (exemple : les règles d'architecture, une
fois par module).

## Les tests d'architecture

[`ReglesArchitecture.cs`](https://github.com/axilog-net/Netprint_Prototype/blob/main/tests/NetPrint.Architecture.Tests/ReglesArchitecture.cs)
inspecte les DLL compilées avec la bibliothèque NetArchTest :

| Test | Règle |
| --- | --- |
| `Le_socle_ne_depend_ni_du_noyau_ni_des_modules` | Module → Noyau → Socle |
| `Le_noyau_ne_depend_d_aucun_module` | idem |
| `Un_module_ne_reference_que_les_contrats_des_autres_modules` | deux modules ne se référencent jamais |
| `Les_ecrans_n_accedent_jamais_a_la_base` | écrans minces : pas de `System.Data`, ni `Donnees/` dans `Ecrans/` |
| `Les_connexions_Db2_s_ouvrent_par_le_Socle` | jamais `OpenAsync` ni `Open` direct |

Quand on ajoute un module, on l'ajoute à la liste `Modules` de ce fichier (voir
[Menu, accueil et modules](../portail/navigation-modules.md#ajouter-un-module)).

## Les tests sur la base de test : `[FactDb2]`

```csharp title="tests/NetPrint.Modules.Ventes.Tests/BaseDeTest.cs"
public static class BaseDeTest
{
    public const int Societe = 8;
    public const int CompteGeneral = 411100;
    public const int CompteClient = 376;
    // …
}
```

- `[FactDb2]` : le test lit NP11F de test. Sans chaîne de connexion (sur GitHub, ou un poste non configuré), il est
  **ignoré**, pas en échec.
- `[FactDb2Ecriture]` : le test écrit dans NP11F. Il ne tourne que si la variable d'environnement
  `NETPRINT_TESTS_ECRITURE=1` est posée, et il nettoie ce qu'il a créé.
- Données d'essai convenues : **société 8, client 411100 376**. Jamais d'écriture hors de ces données : la base est
  partagée par les deux développeurs.

## Les tests d'écrans : bUnit

bUnit affiche un écran **en mémoire**, sans navigateur, sans base et sans session. Le test clique, saisit, répond aux
dialogues et vérifie le HTML produit.

```csharp title="tests/NetPrint.Modules.Ventes.Tests/Ecrans/FenetresConsultationDevisTests.cs (extrait)"
public sealed class FenetresConsultationDevisTests : ContexteEcran
{
    private readonly IComplementsDevis complements = Substitute.For<IComplementsDevis>();   // doublure du service

    public FenetresConsultationDevisTests()
    {
        Services.AddSingleton(complements);
    }

    [Fact]
    public void Documents_lecture_impossible_le_compteur_de_la_liste_ne_change_pas()
    {
        complements.LireDocumentsAsync(Cle, Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("SQL0913"));
        var fermetures = new List<int?>();
        var f = Documents(fermetures);                 // affiche la fenêtre Documents

        Clic(Bouton(f, "Fermer"));

        Assert.Contains(Notifications.Liste, n => n.Message == "Lecture des documents impossible : SQL0913");
        Assert.Equal([null], fermetures);
    }
}
```

Ce qu'il faut voir :

- **Le service est remplacé par une doublure.** `Substitute.For<IComplementsDevis>()` (bibliothèque NSubstitute)
  fabrique un faux `IComplementsDevis`. On lui dit quoi répondre (ici : lever une erreur SQL0913). C'est possible parce
  que l'écran ne connaît que l'interface (voir [Les interfaces](csharp-pour-windev.md#les-interfaces-des-contrats)).
- **`Dialogues` et `Notifications` sont les vrais.** Le test lit `Notifications.Liste` pour vérifier le message.
- **`Clic`, `Changer`, `Soumettre`** viennent de `ContexteEcran` (et non `Click()` de bUnit) : ils attendent que l'écran
  ait fini de traiter l'événement. Sans cela, les tests échouent au hasard sur GitHub.

Ce qu'un test d'écran vérifie, au minimum (README, § Tests) : rien n'est chargé à l'ouverture, les boutons sont actifs
ou grisés selon l'état, grisés pendant un traitement, les messages d'erreur s'affichent, la navigation va à la bonne
adresse.

## Avant chaque commit

```
dotnet test NetPrint_Prototype.slnx
```

ou *Test* → *Exécuter tous les tests* dans Visual Studio. Les tests d'architecture prennent quelques secondes : ce sont
ceux qui attrapent le plus vite une erreur de rangement.

**Rapport** (03/12/2026, `Directory.Build.targets`) : chaque `dotnet test` écrit son rapport `.trx` dans
`TestResults\jj-mm` à la racine du dépôt (ex. `TestResults\03-12`), sans option à taper. C'est ce rapport que Claude relit
pour analyser les échecs. Le dossier est ignoré par git.

**Tests DB2 dont le jeu d'essai a changé** : un test d'intégration qui échoue parce que les données de la base de test ont
bougé (pré-BL, facture, ligne EDI supprimés ou modifiés), et non à cause du code, est marqué
`[FactDb2(Skip = "DONNÉES DB2 (jj/mm) : … Échec : <message>")]`. Il apparaît alors comme **ignoré**, avec ce motif, et
ne masque plus les vrais échecs. Pour le réactiver : choisir un autre jeu d'essai dans la base, puis retirer le `Skip`.

**Mesures de durée faussées par la charge** : un garde-fou de vitesse qui dépasse de peu quand tous les projets de tests
tournent en même temps (sans régression du code) est marqué `[Fact(Skip = "DURÉE (jj/mm) : …")]` et se lance seul
(`dotnet test <projet> --filter <nom>`, `Skip` retiré). Premier cas : `ExportExcelTests.Fabriquer_10000_lignes_en_moins_de_15_secondes` (04/12).
