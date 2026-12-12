# Whisper Windows · 0.6.0 Preview 2

## Get started

Choose a speech model in the first-launch tour. Tiny English downloads about 74 MiB. Large v3 Turbo, the default, downloads about 547 MiB. Wait for **Ready to dictate**.

Click a text field, hold **Win + Ctrl + .** while speaking, then release. If the app cannot confirm the paste target, use **Ctrl + V**. Click a shortcut in **Settings** and press the new combination. Press Esc to cancel.

## Choose a transcription device

In **Settings → Speech recognition**, Automatic prioritizes a dedicated Vulkan GPU. Pick an available GPU or CPU to change it. Check the active device shown below the selector. If your GPU is missing, check the laptop’s graphics drivers and restart Whisper Windows. Base or Tiny can improve response time on CPU.

## Record a meeting

Get everyone's permission. **Include all PC audio** captures notifications too. Press **Win + Ctrl + ,** or the red record button and wait for the timer. The floating timer stays visible when you hide the main window. Press the meeting shortcut again or select **Stop** and keep the app running while it transcribes. Use **Library** to find the transcript.

Speaker detection downloads about 25 MiB on first use. For optional summaries, start Ollama separately and choose an installed chat model in **Settings → Meeting summaries**. Check speaker labels, names and action items against the transcript.

## Files and privacy

Meeting audio is temporarily stored on disk. Notes are plain Markdown in the folder shown in Settings. Saving dictations is optional. Clearing session history leaves saved files in place. Your last dictation may remain on the clipboard.

Closing the window hides the app. To exit, choose **Quit Whisper Windows** from the system tray.

[User guide](https://github.com/ramamoo3/Whisper-Windows/blob/dev/docs/Meetings.md) · [Report a problem](https://github.com/ramamoo3/Whisper-Windows/issues/new/choose)

Please keep private recordings, transcripts and personal information out of bug reports.
