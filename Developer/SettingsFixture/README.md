# Settings input fixture

Build `SettingsFixture.csproj` with the RimWorld build wrapper for 1.6 or 1.7 and the Harmony dependency. Stage this folder's `About` directory and the resulting `<version>/Assemblies/SpineSettingsFixture.dll` as a separate mod. Include it alongside the RimWorld Agent bridge and the provider under test in a disposable game session.

The 1.7 fixture registers its own page with the loaded Spine provider. Open it with `dev-run open-mod-settings CoolNether123.Dev.SpineSettingsFixture` to check the shared hint in a second mod. The 1.6 lane uses Task Break for this check.

Open the consumer page or create its world target through the bridge. Write one command per line to `SpineSettingsFixture.plan` in that session's Config folder. For example, a Faction Lens world-map check can use this plan.

```text
assert window=False
alt bind:colors.hostile
assert window=True
assert query=
assert highlight=colors.hostile
assert pulse=True
assert selection=0
snapshot
```

Send `dev-run bwt-debug-action RunSettingsFixture` to the session. Read `SpineSettingsFixture.result` after the plan ends. Each assertion records the observed value. A missing target, a failed assertion or an error fails the check. A snapshot lists drawer state and recently rendered target names.

The actions are `click`, `alt`, `middle`, `ctrlshift`, `double`, `scroll` and `type`. Target names include `search`, `hint`, `advanced`, `row:<setting ID>`, `menu:<option label>` and `node:<visible label>`. For example, `click search` followed by `type other` posts a key event for each character. The fixture observes the loaded provider through Harmony and runs input during OnGUI. Its project and assembly are separate from the player mod.

Unity filters window input in a background lane. On 1.6 the fixture installs an event inside the addressed window and lets its controls read the raw phase until consumed. It maps the screen point into the active GUI clip and tracks the mouse capture ID across the posted press and release. On 1.7 the bridge dispatches the events. The menu sees the fixture pointer between frames. Use `dismiss-welcome` before targeting a BWT header covered by the welcome overlay. It invokes BWT's normal dismissal in the session profile.

The optional commands `store-probe write` and `store-probe read` exercise a fixture key in the actual preferences store. The write replaces the key twice. The read expects the second value. Use the same preferences file in a fresh game process to test a restart. Check the visible view and gesture separately.
