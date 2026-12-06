# Publishing com.syncverse.unity

Who: Ahmed makes the repo public and publishes the draft release `v0.3.0`. Mohammed uploads to the Asset Store and submits it to OpenUPM.

The release artifacts are on the **draft** GitHub release `v0.3.0` (Releases page, visible to org members). The tag `v0.3.0` already exists and points at `5c55ebd` (the 0.3.0 commit, `package.json` version 0.3.0); publishing the draft only makes the release public, it does not move the tag.

0.2.1 is never released on its own: its draft (which targeted `main`, by then 0.3.0) was deleted, and its two changes ship in 0.3.0 (see `CHANGELOG.md`). There is no `v0.2.1` tag; do not create one. Before publishing any draft, check that its tag (or target commit) has the version in `package.json` that the release name says.

| Store | Artifact | Built by |
|---|---|---|
| OpenUPM | none to upload: OpenUPM builds tag `v0.3.0` from the public repo (the same files as `com.syncverse.unity-0.3.0.tgz`, which is attached for reference) | `npm pack` |
| Unity Asset Store | `SyncVerse-0.3.0.unitypackage` (hybrid package: `Packages/com.syncverse.unity/...`), with `SyncVerse-0.3.0.contents.tsv` and `SHA256SUMS` | `release-automation/tools/make-unitypackage.py` |
| Git URL (works today for org members) | `https://github.com/simple-yet-efficient/syncverse-unity.git#v0.3.0` (the tag exists) | nothing |

`.npmignore` keeps `CLAUDE.md`, `PUBLISHING.md` and `Tools~/` out of the OpenUPM/npm tarball. The `.unitypackage` leaves out `CLAUDE.md` and `PUBLISHING.md`.

## Needed first

- [ ] Repo public (OpenUPM clones it anonymously; the Asset Store listing links to it).
- [ ] Release `v0.3.0`: publish the draft release (`gh api -X PATCH repos/simple-yet-efficient/syncverse-unity/releases/<id> -F draft=false`, id from `gh api repos/simple-yet-efficient/syncverse-unity/releases --jq '.[] | select(.tag_name=="v0.3.0") | .id'`). The tag exists already; first check `gh api repos/simple-yet-efficient/syncverse-unity/git/refs/tags/v0.3.0 --jq .object.sha` is `5c55ebd0f5ade19e6ffbbd3c20805684bf34606e`. Then change `#v0.2.0` to `#v0.3.0` in the README install lines.
- [ ] Asset Store: the publisher account (https://assetstore.unity.com/publishers/23076) and a new package draft in the Publisher Portal (name "SyncVerse", category Tools / Network, price free). Listing copy: syncverse-unity#3.
- [ ] OpenUPM: a GitHub login to submit with (the "hunter"); a 1200x630 banner is optional.

## Asset Store upload

1. `gh release download v0.3.0 -R simple-yet-efficient/syncverse-unity -p 'SyncVerse-*' -p SHA256SUMS && sha256sum -c SHA256SUMS`
2. Open any Unity 2021.3+ project with *Asset Store Publishing Tools* installed (Package Manager > My Assets, or `com.unity.asset-store-tools`).
3. **Tools > Asset Store > Uploader**, sign in, pick the "SyncVerse" draft, choose **Pre-exported .unitypackage**, select `SyncVerse-0.3.0.unitypackage`, **Upload**.
4. Optional: **Tools > Asset Store > Validator** (category Tools/Network) on a project that imported the package.
5. Publisher Portal: fill the listing from syncverse-unity#3, add the images, release notes = the `0.3.0` CHANGELOG section, **Submit**.

Importing the package puts the SDK under `Packages/com.syncverse.unity` as an embedded package; Package Manager then installs its dependency `com.unity.nuget.newtonsoft-json` from Unity's registry.

## OpenUPM

1. After the repo is public and the tag exists: https://openupm.com/packages/add/ with repo `simple-yet-efficient/syncverse-unity`, or a PR to `openupm/openupm` adding `data/packages/com.syncverse.unity.yml` (draft: `release-automation/openupm/com.syncverse.unity.yml`).
2. OpenUPM builds every new `v*` tag on its own. Check https://openupm.com/packages/com.syncverse.unity/ a few minutes after the merge.
3. Users: `openupm add com.syncverse.unity`.

## Rebuilding the artifacts

```bash
git clone git@github.com:simple-yet-efficient/release-automation.git
mkdir -p host/Packages && git -C syncverse-unity archive v0.3.0 | tar -x -C host/Packages --one-top-level=com.syncverse.unity
python3 release-automation/tools/make-unitypackage.py --root host --include Packages/com.syncverse.unity \
  --exclude '*/PUBLISHING.md' --name SyncVerse --out dist/SyncVerse-0.3.0.unitypackage
python3 release-automation/tools/make-unitypackage.py --root host --include Packages/com.syncverse.unity \
  --exclude '*/PUBLISHING.md' --name SyncVerse --list > dist/SyncVerse-0.3.0.contents.tsv
git -C syncverse-unity worktree add --detach ../sdk-v0.3.0 v0.3.0 && (cd sdk-v0.3.0 && npm pack --pack-destination ../dist)
(cd dist && sha256sum SyncVerse-0.3.0.contents.tsv SyncVerse-0.3.0.unitypackage com.syncverse.unity-0.3.0.tgz > SHA256SUMS)
```

On a tag, `.github/workflows/release.yml` (when added from `release-automation/examples/syncverse-unity-release.yml`) does the same in CI.

Build from the tag, not `HEAD`: `main` moves on after a release (docs), and the artifacts must match the tagged commit. The output is reproducible: the same tag gives the same sha256.

Verification done for 0.3.0 (2026-12-06, no Unity licence on our side), from tag `v0.3.0` (`5c55ebd`):

- Structure check: 85 entries (65 files, 20 folders). Every entry has a `.meta` whose GUID matches, there are no duplicate GUIDs or paths, every packed file is byte-identical to the tag, and no visible file is missing (`CLAUDE.md` and `PUBLISHING.md` are left out).
- `Tools~/compile-check.sh` in `unityci/editor:ubuntu-6000.3.30f1-webgl-4` on the files unpacked from the `.unitypackage` alone: Runtime for WebGL, Standalone and the editor, the Editor assembly, and the 61 EditMode tests (golden vectors including the voice grant messages, streams, cloud) pass.
- `com.syncverse.unity-0.3.0.tgz`: 152 files, each byte-identical to the tag (`.npmignore` drops `CLAUDE.md`, `PUBLISHING.md` and `Tools~/`).

| Asset | sha256 |
|---|---|
| `SyncVerse-0.3.0.unitypackage` | `ba3926d1b590c8d054424d1484638cc592325dce6766c91453742781bf425617` |
| `com.syncverse.unity-0.3.0.tgz` | `25334cdd74b4d430b072a8cefb885935e6d05f53601795695e520fa510e1fb2f` |
| `SyncVerse-0.3.0.contents.tsv` | `0dd0a495775b95472672b382bde884e5aa5aed32c74cb6bbf59ad6c925aac2a9` |

An import into a real editor is in Mohammed's checklist. The Chat and Voice `.unitypackage`s bundle this same SDK (0.3.0).
