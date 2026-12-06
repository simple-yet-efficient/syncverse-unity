# Publishing com.syncverse.unity

Who: Ahmed makes the repo public and publishes the draft release, which creates tag `v0.2.1`. Mohammed uploads to the Asset Store and submits it to OpenUPM.

The release artifacts are on the **draft** GitHub release `v0.2.1` (Releases page, visible to org members). A draft creates no tag until it is published.

| Store | Artifact | Built by |
|---|---|---|
| OpenUPM | none to upload: OpenUPM builds tag `v0.2.1` from the public repo (the same files as `com.syncverse.unity-0.2.1.tgz`, which is attached for reference) | `npm pack` |
| Unity Asset Store | `SyncVerse-0.2.1.unitypackage` (hybrid package: `Packages/com.syncverse.unity/...`), with `SyncVerse-0.2.1.contents.tsv` and `SHA256SUMS` | `release-automation/tools/make-unitypackage.py` |
| Git URL (works today for org members) | `https://github.com/simple-yet-efficient/syncverse-unity.git#v0.2.1` once the tag exists | nothing |

`.npmignore` keeps `CLAUDE.md`, `PUBLISHING.md` and `Tools~/` out of the OpenUPM/npm tarball. The `.unitypackage` leaves out `CLAUDE.md` and `PUBLISHING.md`.

## Needed first

- [ ] Repo public (OpenUPM clones it anonymously; the Asset Store listing links to it).
- [ ] Tag `v0.2.1`: publish the draft release (`gh api -X PATCH repos/simple-yet-efficient/syncverse-unity/releases/<id> -F draft=false`, id from `gh api repos/simple-yet-efficient/syncverse-unity/releases --jq '.[] | select(.tag_name=="v0.2.1") | .id'`). Then change `#v0.2.0` to `#v0.2.1` in the README install lines.
- [ ] Asset Store: the publisher account (https://assetstore.unity.com/publishers/23076) and a new package draft in the Publisher Portal (name "SyncVerse", category Tools / Network, price free). Listing copy: syncverse-unity#3.
- [ ] OpenUPM: a GitHub login to submit with (the "hunter"); a 1200x630 banner is optional.

## Asset Store upload

1. `gh release download v0.2.1 -R simple-yet-efficient/syncverse-unity -p 'SyncVerse-*' -p SHA256SUMS && sha256sum -c SHA256SUMS`
2. Open any Unity 2021.3+ project with *Asset Store Publishing Tools* installed (Package Manager > My Assets, or `com.unity.asset-store-tools`).
3. **Tools > Asset Store > Uploader**, sign in, pick the "SyncVerse" draft, choose **Pre-exported .unitypackage**, select `SyncVerse-0.2.1.unitypackage`, **Upload**.
4. Optional: **Tools > Asset Store > Validator** (category Tools/Network) on a project that imported the package.
5. Publisher Portal: fill the listing from syncverse-unity#3, add the images, release notes = the `0.2.1` CHANGELOG section, **Submit**.

Importing the package puts the SDK under `Packages/com.syncverse.unity` as an embedded package; Package Manager then installs its dependency `com.unity.nuget.newtonsoft-json` from Unity's registry.

## OpenUPM

1. After the repo is public and the tag exists: https://openupm.com/packages/add/ with repo `simple-yet-efficient/syncverse-unity`, or a PR to `openupm/openupm` adding `data/packages/com.syncverse.unity.yml` (draft: `release-automation/openupm/com.syncverse.unity.yml`).
2. OpenUPM builds every new `v*` tag on its own. Check https://openupm.com/packages/com.syncverse.unity/ a few minutes after the merge.
3. Users: `openupm add com.syncverse.unity`.

## Rebuilding the artifacts

```bash
git clone git@github.com:simple-yet-efficient/release-automation.git
mkdir -p host/Packages && git -C syncverse-unity archive HEAD | tar -x -C host/Packages --one-top-level=com.syncverse.unity
python3 release-automation/tools/make-unitypackage.py --root host --include Packages/com.syncverse.unity \
  --exclude '*/PUBLISHING.md' --name SyncVerse --out dist/SyncVerse-0.2.1.unitypackage
(cd syncverse-unity && npm pack --pack-destination ../dist)
```

On a tag, `.github/workflows/release.yml` (when added from `release-automation/examples/syncverse-unity-release.yml`) does the same in CI.

Verification done for 0.2.1 (no Unity licence on our side): structure check (every entry has a `.meta` whose GUID matches, paths match `git ls-files`, bytes identical), and `Tools~/compile-check.sh` run inside `unityci/editor:ubuntu-6000.3.30f1-webgl-4` on the files unpacked from the `.unitypackage` alone: Runtime for WebGL, Standalone and the editor, the Editor assembly, and the 59 EditMode tests (golden vectors, streams, cloud) pass. An import into a real editor is in Mohammed's checklist.
