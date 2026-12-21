# Sign-in setup (Google and GitHub)

PCUS can back up its settings to the user's own cloud account:

| Provider | Where the backup goes | Permission PCUS asks for |
|---|---|---|
| **GitHub** | A **secret Gist** named `pcus-settings.json` in the user's account | `read:user user:email gist` |
| **Google** | The hidden **app data folder** of the user's Google Drive (PCUS cannot see any other Drive file) | `openid email profile drive.appdata` |

Only settings are backed up (language, limits, overlay, refresh rate, …). Computer-specific values such as *Start with Windows* are not.
Tokens are stored encrypted for the current Windows user (DPAPI) in `%AppData%\PCUS\account.dat`.

To turn sign-in on, the developer who builds PCUS creates two free "client ids" once. Without them the Account card in Settings says sign-in is not configured; the rest of PCUS works normally.

## 1. GitHub (about 2 minutes)

1. Open **GitHub → Settings → Developer settings → OAuth Apps → New OAuth App** (<https://github.com/settings/applications/new>).
2. Fill in:
   - **Application name:** `PCUS`
   - **Homepage URL:** `https://github.com/snmustafa/PCUS`
   - **Authorization callback URL:** `http://127.0.0.1` (not used by PCUS, but the form requires one)
3. Click **Register application**.
4. On the app page, tick **Enable Device Flow** and click **Update application**.
5. Copy the **Client ID**. A client secret is **not** needed (PCUS uses the device flow: it shows a short code, the user enters it at github.com/login/device).

## 2. Google (about 5 minutes)

1. Open <https://console.cloud.google.com/> and create a new project (for example `PCUS`).
2. **APIs & Services → Library →** search **Google Drive API → Enable**.
3. **Google Auth Platform** (OAuth consent screen):
   - **Branding:** app name `PCUS`, your support e-mail, developer contact e-mail.
   - **Audience:** user type **External**.
   - **Data access → Add or remove scopes:** add `openid`, `.../auth/userinfo.email`, `.../auth/userinfo.profile` and `.../auth/drive.appdata`.
4. **Clients → Create client →** application type **Desktop app**, name `PCUS` → **Create**.
5. Copy the **Client ID** (`…apps.googleusercontent.com`) and the **Client secret** (`GOCSPX-…`).
   For desktop apps Google states that this secret is not treated as confidential; it is still kept out of the repository (see below).
6. **Audience → Publishing status:**
   - While the app is in **Testing**, only the accounts added under **Test users** can sign in, and Google expires their sign-in after 7 days.
   - Click **Publish app** so that anyone can sign in. The scopes above are not "sensitive" or "restricted", so Google does not require a security review; follow any brand-verification prompt Google shows.

## 3. Put the ids into the build

Run **`setup-login.bat`** in the repository folder and paste the values. It writes `src\PCUS\oauth.json`:

```json
{
  "GitHubClientId": "Ov23li...",
  "GoogleClientId": "1234-abc.apps.googleusercontent.com",
  "GoogleClientSecret": "GOCSPX-..."
}
```

Then run `build.bat` (or `publish-github.bat`). The file is embedded into `PCUS.exe` at build time.
`src/PCUS/oauth.json` is listed in `.gitignore`, so it is never uploaded to GitHub (GitHub's push protection would also block a Google secret).

A user can also place an `oauth.json` with the same format in `%AppData%\PCUS\`; values there override the embedded ones.

## Troubleshooting

| Message / symptom | Cause |
|---|---|
| "Sign-in isn't configured in this build" | `src\PCUS\oauth.json` was missing when the exe was built. |
| GitHub: "device flow is disabled" | **Enable Device Flow** is not ticked on the OAuth App. |
| Google: "Access blocked: app has not completed verification" | The app is in **Testing** and the account is not a test user. Add it or publish the app. |
| Google: "redirect_uri_mismatch" | The client type is not **Desktop app**. Create a Desktop client. |
| Google: "Google Drive API has not been used in project" | Enable the Drive API (step 2). |
