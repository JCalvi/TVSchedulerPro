# TV Scheduler Pro privacy policy

TV Scheduler Pro runs on the Windows recorder PC. Normal operation does not require a TVSP cloud account. The recorder listens locally by default at http://localhost:8420/. Enabling network access changes who can connect.

## What stays on the recorder

The service keeps its profile in `%ProgramData%\TV Scheduler Pro Windows`. This may include schedules, matching rules, tuner and channel details, guide data, paths, logs, authentication settings and an access key. The browser uses a session cookie and saves interface preferences locally. Recordings, artwork and XML/NFO files are written to the locations you configure.

Treat the profile, backups and logs as private. They can identify programmes, file paths, network locations and accounts. Remove secrets and personal details before posting diagnostics to a public issue.

## When data leaves the PC

| Feature | What is shared and with whom |
| --- | --- |
| Tray update check | Only when requested, the tray contacts GitHub for the latest public release and changelog. Download and Install retrieves the installer, checksums and attestation from GitHub and its download hosts. Sigstore retrieves public trust metadata for verification. These services see the requesting IP, requested URLs and HTTP headers. Recordings, access keys and schedule details stay local. |
| Station list | The build retrieves public transmitter data from the [Australian Communications and Media Authority](https://www.acma.gov.au/list-transmitters-licence-broadcast). An online station update from the recorder also contacts ACMA. The web server can see the requesting IP address and request headers. [ACMA privacy policy](https://www.acma.gov.au/privacy-policy). |
| Programme guides | Remote XMLTV sources receive requests to the configured URL, including any configured authentication. Scheduled updates can run unattended. Use a local guide file to avoid remote downloads by TVSP. |
| Email | Configured mail servers and recipients receive enabled notifications and reports, which can include programme, scheduling or error information. |
| Network access and Kodi | Authorised clients can request guide, schedule and recorder data. Depending on the feature, clients can also access recordings or live TV. Keep access keys private and limit access to intended clients. |
| Network paths and tasks | A shared folder receives the files you direct there. External commands and scheduled tasks run under their own configuration and can transfer data independently. Review imported settings before enabling them. |

The operators of your chosen guide, email and storage services set their own privacy policies. [GitHub's privacy statement](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement) covers downloads and project interactions on GitHub. SignPath is proposed for build-time signing. It is not a recorder service.

## Control and removal

Review Network Access, EPG Sources, mail settings, recording paths and automated tasks to control these connections. Disable unwanted schedules and remote sources. Removing the installed application retains the recorder profile and recordings for future use. Back up anything you need before separately removing data, browser site storage, exported backups or shared files. Removing local copies cannot delete reports already sent to recipients.
