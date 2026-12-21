# Code signing policy

TV Scheduler Pro currently publishes **unsigned** Windows releases. This project is preparing an application to SignPath Foundation. Signing has not been enabled.

If accepted, the signing credit will be “Free code signing provided by [SignPath.io](https://signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).”

## Responsibilities

| Role | Project member | Responsibility |
| --- | --- | --- |
| Author and committer | [John Calvi](https://github.com/JCalvi) | Maintains the source, dependencies and build workflows. |
| Reviewer | [John Calvi](https://github.com/JCalvi) | Reviews changes from other contributors before merging, including changes to the build and release process. |
| Signing approver | [John Calvi](https://github.com/JCalvi) | Checks the source revision, tests and proposed files and manually approves each signing request if signing is enabled. |

Anyone with repository or signing privileges must use multi-factor authentication on GitHub and, where applicable, SignPath. Contributors can propose changes by pull request. A contributor cannot authorise signing by submitting a change.

## Release process

1. The [Windows recorder workflow](.github/workflows/windows.yml) builds the recorder and capture components on a GitHub-hosted runner, tests the interface in Edge and exercises installation, upgrade and removal.
2. The [release workflow](.github/workflows/release.yml) checks the originating repository, workflow, branch and successful result. A read-only job scans the installer and ZIP with Microsoft Defender. The job tries Microsoft’s direct security intelligence source, the configured update sources, then the direct source again. Each attempt must complete the update and confirm that Defender is enabled with signatures at most 24 hours old before scanning can start. If all three attempts fail, publication stops. Publication requires an explicit clean result for each file. The publishing job verifies both files against the scanned hashes before releasing them with SHA-256 checksums. A scan describes one set of definitions and cannot guarantee the result on another PC.
3. If signing is introduced, only eligible TVSP binaries built from reviewed project source may be submitted. The approver must verify their origin, product name and version. Upstream binaries must retain their own identity. A signed release must pass signature verification before publication, with checksums calculated from the final files.

## Verify a download

[GitHub artifact attestations](README.md#verify-a-download) link each new installer and manual ZIP to the Windows workflow and source revision. Publication requires both attestations to verify against the tested commit on `main`. Authenticode signing remains pending.

Download the package and `SHA256SUMS.txt` from the **same** [release](https://github.com/JCalvi/TVSchedulerPro/releases). In PowerShell, run the command for the file you downloaded and compare the hash with its entry.

```powershell
Get-FileHash .\TVSchedulerPro-Setup-x64.exe -Algorithm SHA256
Get-FileHash .\TVSchedulerPro-win-x64.zip -Algorithm SHA256
```

If antivirus software flags a package, leave it quarantined. Record the release tag, detection name and security intelligence version. Do not post personal paths or logs containing credentials. Report the detection to the maintainer and the antivirus vendor for review. [Microsoft Security Intelligence accepts file submissions](https://www.microsoft.com/en-us/wdsi/filesubmission).

A match checks the download against the published file. It does not establish the publisher's identity. If the hash differs, do not run the file. Report the release tag and filename through [GitHub Issues](https://github.com/JCalvi/TVSchedulerPro/issues) without attaching credentials or private recordings.

[Privacy policy](PRIVACY.md) · [Licence and component notices](NOTICE.md) · [SignPath Foundation terms](https://signpath.org/terms)
