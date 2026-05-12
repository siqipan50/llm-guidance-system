# Behavior Guidance Transfer Checklist

Use this checklist before demonstrating the system or importing it into another Unity project.

## Package Contents

The portable package should include:

- `Assets/Scripts/BehaviorGuidance`
- `Assets/Editor/BehaviorGuidanceInstaller.cs`
- `Assets/StreamingAssets/behavior_task_flow_static_magnetic.json`
- `Assets/StreamingAssets/behavior_task_flow_static_electric.json`
- `Assets/StreamingAssets/behavior_task_flow_wave_polarization.json`
- `Assets/StreamingAssets/behavior_task_flow_template.json`

It should not include generated logs, generated policies, local PDF files, personal API keys, or personal absolute paths.

## Import Steps

1. Import `BehaviorGuidancePortable.unitypackage`.
2. Open the target experiment scene.
3. Run `Tools > Behavior Guidance > Install In Current Scene`.
4. Run `Tools > Behavior Guidance > Add Probes To Scene Objects`.
5. Add missing `BehaviorGuidanceProbe` components manually to important grabbable objects, buttons, containers, or observation regions.
6. Select `GuidanceSystem` and configure `BehaviorGuidanceLLMClient`.
7. Press Play and wait for the status overlay to show `Guidance Active`.

## Required Local Configuration

Configure these locally after import:

- `Use LLM`: enable for real OpenAI feedback.
- `Model`: the OpenAI model string, for example `gpt-4.1-mini`.
- `Open AIApi Key`: leave blank for shared scenes; prefer `OPENAI_API_KEY`.
- `Api Key Environment Variable`: usually `OPENAI_API_KEY`.
- `Lab Manual Path`: set to the local folder or PDF before a demo run.
- `Generate Task Policy On Start`: enabled for thesis-mode transfer tests.
- `Require Startup Policy For Monitoring`: enabled for thesis-mode evidence.

## Privacy Check

Before sharing the project or package:

1. Clear `Open AIApi Key` in every `GuidanceSystem`.
2. Clear `Lab Manual Path` if it points to a personal folder.
3. Do not include `Application.persistentDataPath` logs unless intentionally anonymized.
4. Re-export `BehaviorGuidancePortable.unitypackage`.
5. Run a text scan for `sk-` and personal paths before sending files.

## Functional Verification

A successful transfer test should show:

- Startup policy generation finishes.
- Status overlay changes from `Guidance Preparing` to `Guidance Active`.
- Observable interactions are logged as `actor -> target`.
- A deliberately premature action is logged as `wrong_sequence`.
- The system logs `FEEDBACK ... source=llm_real`.
- After the learner follows the hint, a later event is logged as `progress`.
- A final run can reach `currentStep=COMPLETED` for at least one scene.

## Known Transfer Limits

The module is portable as a Unity guidance layer, but it still depends on target-scene affordances. A new project may need light scene adaptation if object names are unclear, colliders are missing, trigger volumes do not fire, or the lab task cannot be represented by `mouse_down`, `transform_moved`, or `trigger_enter` events.
