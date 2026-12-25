# TOKENER Privacy Policy

Version 2.1 · TOKENER for Windows

TOKENER is an independently developed third-party tool. OpenAI does not sponsor or endorse TOKENER and has no affiliation with it. Please read this policy first. TOKENER connects to Codex to check usage only after you select “Agree to both and continue”. Selecting “Decline and exit” or closing the first-run prompt exits the app.

## What TOKENER checks

To display quota, calculate statistics and send alerts, TOKENER uses the local Codex component to check the current account’s sign-in status, plan, usage percentages, reset times, credits, reset cards and daily token counts. To detect account or workspace changes, it uses the user ID or email address and workspace name in the response to generate a value for comparison during the current run. Neither the identifiers nor this value are written to settings, reports or diagnostic summaries. When TOKENER detects a change, it clears previous statistics and alerts. If the service provides too little identifying information, TOKENER may miss some account switches within the same connection.

TOKENER checks daily usage when you open the details panel. If you enable monthly estimates for a single quota window or personal budget alerts, it also updates daily statistics in the background during quota checks. Turning off token charts and analytics stops further daily usage queries and pauses related budgets and alerts. Personal budgets are for guidance only and do not limit account use.

## Quota history

Quota history is on by default. During the current run, TOKENER keeps up to 24 hours of online quota readings, check times and reset times in memory to chart usage and compare drops. History may include usage on other devices signed in to the same account. This feature does not read local session files, make additional network requests or write its records to disk, CSV files or diagnostic summaries.

Selecting “Clear” on the history page removes existing records. Recording resumes with the next reading. Turning off quota history in Settings → Details immediately clears the records and stops recording. Exiting the app or detecting an account switch also clears the records. Presentation mode hides the history page while background syncing continues according to your settings.

## Desktop pet and speech bubbles

The desktop pet is on by default. It detects quota changes locally using the readings already available on the taskbar. If you enable alerts for the outer or inner ring, a speech bubble may display the remaining percentage for that quota window above other windows. The pet makes no additional account queries and uses neither the microphone nor the speakers. TOKENER generates speech bubbles locally. You cannot type messages into them, and the app does not send them to a chat service.

While you hold the pet, the app uses the current pointer position to detect dragging and shaking. This stops when you release the mouse button or the app loses mouse capture. The pet does not log your actions, store pointer paths or upload them. Your local settings store whether the pet is on, its roaming preference, its size and the alert settings for each ring. In Settings → Pet, you can turn off individual alerts or hide the pet. Before sharing your screen, you can enable presentation mode to hide both the pet and its speech bubbles.

## Task planning and focus reviews

Task planning uses existing online quota readings and reset times to calculate recent usage rates locally for each quota window. Samples cover the last 30 minutes. When you start a focus session or schedule a start reminder, the app keeps the timer, reserve threshold, starting and ending readings and the last five session reviews in memory. Readings reflect changes across the whole account and may include usage on other devices. Task planning does not require access to conversations or permission to read local sessions.

You can clear recent records on the review page. Timers and scheduled reminders continue if you close the panel or hide the planner shortcut. When you exit the app or it detects an account switch, it clears the samples, timers, scheduled reminders and reviews. TOKENER does not write this information to preferences, CSV files or diagnostic summaries. Focus and start reminders follow the same display and clearing rules as other alerts in the notification center.

## Optional access to local sessions

This option is off by default. If you turn it on, TOKENER monitors the sessions folder under CODEX_HOME. If CODEX_HOME is unset, it uses .codex\sessions under your user folder. To speed up syncing or display recent readings during network problems, each scan checks at most 12 recent session files and reads up to the last 256 KiB of each file.

These excerpts may contain conversations, code or file paths. The app filters for quota events in memory and does not save separate copies of the excerpts or upload them. After you switch accounts, offline records may belong to the previous account. Turning this option off stops new scans. Online checks remain available.

## Network and third-party services

The Codex component uses your local sign-in state to communicate with the service. Selecting the sign-in option starts the official sign-in process and may change the account used by Codex on this device. Opening the usage page launches your browser. Codex manages credentials. TOKENER does not ask you to paste keys or read auth.json itself. For details on how third-party services process data, see the OpenAI Privacy Policy and any applicable agreements with your organization.

https://openai.com/policies/privacy-policy/

TOKENER has no server for collecting data on behalf of its developer. It does not send usage data, sessions or analytics to the developer, and it contains no advertising trackers. These statements apply only to TOKENER itself. Third-party components may process data according to their own settings.

## Local storage and display

TOKENER saves your preferences, including personal budgets, presentation mode and the global shortcut setting, along with the agreement version and your local session access choice, in %LOCALAPPDATA%\TOKENER\settings.json. If it finds preferences from an older version on first use, it carries over settings such as display and alerts. Enabling launch at startup creates a Windows startup entry for the current user. The installer also registers uninstall information and creates shortcuts.

The app keeps quota readings, analysis results and the latest 30 alerts in memory while it runs. You can clear alert history in the notification center. Exiting the app clears the records. Alerts remain in memory when temporarily muted, during scheduled quiet hours and in presentation mode. Presentation mode hides TOKENER’s taskbar readings, details panel and alert banners while background syncing continues. It does not clear the clipboard and cannot hide other applications, exported files or system dialogs.

Global shortcuts are off by default. If you turn them on, TOKENER registers two fixed key combinations with Windows to toggle the panel and enable presentation mode. It does not record other keystrokes. Turning off the option or exiting the app releases the shortcuts.

## Copying and exporting

Copying the table puts dates and daily token counts on the clipboard. Copying the diagnostic summary includes the app version, component type, connection status, analytics status, local session access setting, taskbar display status, refresh interval and retry count. It excludes account details, usage, file paths and original session text. Windows clipboard history and cross-device sync settings may affect clipboard contents.

When you export a CSV and confirm the location, the app writes dates and token counts to the selected file. Saving to a shared or cloud-synced folder may give other people or services access. TOKENER does not upload the file itself. You are responsible for exported files. Withdrawing consent or uninstalling the app does not delete them.

## Withdrawing consent and deleting data

In Settings → General → Terms and privacy, you can change your local session access choice or select “Withdraw and exit”. Withdrawing consent stops TOKENER’s queries. You will need to agree again the next time you start the app. Exiting does not sign you out of Codex or delete its credentials, sessions or server records.

Uninstalling leaves your preferences in place. To remove them, first turn off launch at startup and exit the app. After uninstalling, delete settings.json from %LOCALAPPDATA%\TOKENER. If an older configuration remains, starting the app again may reimport earlier display preferences. For questions about this policy, use the publisher’s contact details on the download page. Do not post credentials or session content publicly.
