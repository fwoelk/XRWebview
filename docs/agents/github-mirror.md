# GitHub mirror

GitLab (`origin`) is the source of truth: issues, merge requests, CI and releases all live there. The GitHub repo
`fwoelk/XRWebview` is a **push-only mirror** that gets `main` and tags occasionally. It has no issues (disabled), no pull
requests, no Actions and no CI. It is not a fork. Tracked in #63.

## Remotes

| Remote   | URL                                                  | Role            |
| -------- | ---------------------------------------------------- | --------------- |
| `origin` | `https://gitlab.iue.haw-kiel.de/ai/xrwebview.git`    | source of truth |
| `github` | `https://github.com/fwoelk/XRWebview.git`            | mirror          |

Add the mirror remote once per clone: `git remote add github https://github.com/fwoelk/XRWebview.git`.

## Authentication (once per machine)

HTTPS through the GitHub CLI. It handles 2FA in the browser, so no password or token is typed in a terminal.

```bash
brew install gh
gh auth login -h github.com    # GitHub.com → HTTPS → browser
gh auth setup-git              # registers gh as the git credential helper for github.com
```

`gh auth login` alone does not register the helper; without `gh auth setup-git`, `git push github` fails with
`could not read Username`.

## Sync workflow

After merging on GitLab, mirror `main` and tags. Both pushes must be **fast-forwards**: never force-push, the repo is
public.

```bash
git switch main && git pull --ff-only origin main
git push github main
git push github --tags
git ls-remote github refs/heads/main   # should equal: git ls-remote origin refs/heads/main
```

If `git push github main` is rejected as non-fast-forward, the mirror's `main` has commits GitLab lacks. Stop and
investigate instead of forcing.

## Releases

Releases are **not mirrored**. For a new release, create the GitLab release first, push the tag with the sync above,
then recreate it on GitHub:

```bash
glab api projects/:id/releases/<tag>          # copy the description into a file
gh release create <tag> --repo fwoelk/XRWebview --verify-tag \
  --title "<title>" --notes-file <notes.md>
```

Replace internal GitLab URLs in the notes before publishing, since the repo is public. Release assets are not copied
automatically. For v0.1.0 the `.tgz` and the demo APK were downloaded from GitLab
(`glab api projects/:id/packages/generic/...` and `.../uploads/...`) and added with `gh release upload <tag> --repo
fwoelk/XRWebview <file>`. Do the same for any later release that has assets.

## Gotchas

- GitLab-only content (issue links, `gitlab.iue.haw-kiel.de` URLs in docs) is visible on the public repo. Keep secrets
  and internal data out of the history. The history was scanned for keys and credential files before the first push.
- Do not run `gh issue` or `gh pr` here. Issues and MRs belong on GitLab.
- The mirror's `main` is meant to equal GitLab's `main` after each sync, not to receive its own commits.
