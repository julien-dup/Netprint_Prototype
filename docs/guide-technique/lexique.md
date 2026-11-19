# Lexique

Les mots techniques du guide, en une ligne. Le vocabulaire métier (codes, statuts NetPrint) est dans le glossaire de la
rétro-documentation (`retrodoc-saas/glossaire-metier.md`).

| Mot | Sens |
| --- | --- |
| **.NET** | la plateforme de Microsoft sur laquelle tourne le C# (version 10 ici) |
| **API** | point d'entrée appelé par un programme (et non par un écran) : `/api/ventes/devis/…` |
| **Assemblage** (*assembly*) | la DLL produite par un projet |
| **`async` / `await`** | écriture d'une méthode qui attend sans bloquer : voir [Le C#](fondations/csharp-pour-windev.md#lasynchrone-async-et-await) |
| **Blazor** | la technologie des écrans (`.razor`) |
| **bUnit** | bibliothèque des tests d'écrans |
| **Circuit** | la connexion permanente entre un onglet du navigateur et le serveur ; une par onglet |
| **Claim** | une information de la session (profil, société…), rangée dans le cookie |
| **Contrat** | interface publiée par un module dans son projet `.Contrats`, utilisable par les autres modules |
| **Cookie** | petit fichier gardé par le navigateur et renvoyé à chaque requête ; ici, la session chiffrée |
| **Demande de fusion** (*pull request*) | proposition de faire entrer une branche dans `main`, relue par l'autre développeur |
| **Doublure** (*mock*, *substitute*) | faux service utilisé dans un test, qui répond ce qu'on lui dit |
| **Écran mince** | écran qui ne contient ni règle métier ni SQL |
| **Extension** (méthode d') | méthode ajoutée à un type existant (`rd.Texte(3)`) : voir [Le C#](fondations/csharp-pour-windev.md#les-methodes-dextension) |
| **Injection de dépendances** | une classe demande ses services dans son constructeur, l'application les fournit |
| **Interface** | liste de méthodes sans leur code : un contrat ; nom en `I…` |
| **Interactive Server** | mode Blazor où l'écran s'exécute sur le serveur et dialogue avec le navigateur par le circuit |
| **LINQ** | écriture des traitements de listes (`Where`, `Select`, `OrderBy`…) |
| **Mise en page** (*layout*) | composant qui entoure les écrans (`MainLayout.razor`) |
| **NuGet** | le gestionnaire des bibliothèques externes .NET |
| **ODBC** | l'interface standard par laquelle .NET parle à DB2 (pilote IBM i Access) |
| **Prérendu** | première version statique d'un écran avant l'interactif ; désactivé ici |
| **`record`** | classe faite pour porter des données, non modifiable |
| **Routeur** | le composant qui choisit l'écran selon l'adresse (`Routes.razor`) |
| **Scoped** | service créé une fois par utilisateur connecté (par circuit) |
| **Service** | classe qui porte des règles ou un accès aux données, fournie par injection |
| **Singleton** | service créé une seule fois pour toute l'application |
| **Solution** (`.slnx`) | ensemble des projets ouverts ensemble dans Visual Studio |
| **`Task`** | « une opération en cours, qui finira par rendre un résultat » |
| **User secrets** | réglages gardés sur le poste du développeur, hors du dépôt (chaîne de connexion) |
| **xUnit** | bibliothèque des tests (`[Fact]`, `[Theory]`) |
