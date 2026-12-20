# Changelog

What changed in each release of GreenSwamp Mounts. Downloads are on the [Releases page](https://github.com/rmorgan001/GS.Mounts/releases).

**Making a release:** in one pull request, move what's under **Unreleased** into a new `## [x.y.nn] - yyyy-mm-dd` section and set the version (`<Version>` in `Directory.Build.props` and `MyAppVersion` in `installer/GreenSwampMountsSetup.iss`). The patch is two digits and goes up by one each release (0.1.04, then 0.1.05; the last release before this rule is 0.1.3). Merge it, then push the tag `vx.y.nn` on that merge. The release workflow uses that section as the release's notes, and stops if the tag and the version in the files disagree.

Keep **Unreleased** up to date as you go: one entry per change, each saying what it means for the user.

## [Unreleased]
