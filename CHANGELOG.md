# Changelog

What changed in each release of GreenSwamp Mounts. Downloads are on the [Releases page](https://github.com/rmorgan001/GS.Mounts/releases).

**Making a release:** in one pull request, move what's under **Unreleased** into a new `## [x.y.z] - yyyy-mm-dd` section and set the version (`<Version>` in `Directory.Build.props` and `MyAppVersion` in `installer/GreenSwampMountsSetup.iss`). The patch goes up by one each release, written without a leading zero (0.1.4, then 0.1.5): version 0.1.3 cannot read a number like 0.1.04, so would never offer it. Merge it, then push the tag `vx.y.z` on that merge. The release workflow uses that section as the release's notes, and stops if the tag and the version in the files disagree.

Keep **Unreleased** up to date as you go: one entry per change, each saying what it means for the user.

## [Unreleased]
