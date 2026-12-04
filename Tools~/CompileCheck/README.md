# CompileCheck

Builds the package and runs its EditMode tests with the .NET SDK against Unity's managed assemblies, so you can type-check and run the codec tests without an editor license (CI, headless machines).

```bash
cd "Tools~/CompileCheck"
dotnet build SyncVerse.Runtime.csproj   # Runtime + embedded SimpleWebTransport
dotnet build SyncVerse.Editor.csproj    # Editor tooling (Cloud Setup window)
dotnet test  SyncVerse.Tests.csproj     # VectorTests, StreamTests, CloudTests under NUnit
```

Requirements: .NET SDK 8 and a Unity 2021.3 install (default path in `Directory.Build.props`; override with `UNITY_EDITOR_PATH`). No Unity project is needed.

It cannot catch Unity-only issues (serialization, lifecycle order, IL2CPP stripping). Run the EditMode tests in the editor's Test Runner too.
