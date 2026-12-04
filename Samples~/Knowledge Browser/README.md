# Knowledge Workshop

Import the **Knowledge Browser** sample from MToolKit in the Unity Package Manager. The sample needs the normal MToolKit dependencies, including TextMesh Pro, the Input System, VContainer, MessagePipe, UniTask, and Easy Save. It uses the existing sandbox's dependencies and is also usable in a configured MToolKit project.

Select **Tools → MToolKit → Knowledge → Open Workshop Demo** and enter Play Mode.
If **File → Scene Autoload → Load Default Scene On Play** is enabled for another project, turn it off for this session so Play Mode opens the Workshop scene.

- Open **Pause menu → Knowledge** and browse or search for iron. Close Knowledge and resume the workshop.
- Open **Entity inspector → Workshop shears**. Read the authored description, generated properties and table. Follow compatible materials in and out of the entry and use Back to return to the inspector. Change density in the inspector, then reopen iron and shears to compare.
- Open **Foundry notes collection** before collecting anything. The undiscovered members appear as anonymous progress.
- Collect the foundry log, open it through the collection, and read it. Return to the workshop and select **Study furnace temperature**. Reopen the log to read the newly revealed section.
- Select **Save progress**, reset current progress, then **Restore saved progress**. Return to the collection to verify progress, read state and revealed sections.
- Use **Text size** in the Knowledge toolbar, and use the project's Input System UI navigation actions to browse categories, search, results, content, and Back.

The sample stores its progress under the Knowledge Workshop save directory and uses a single named demo profile and save slot. The compiled catalog lives in Resources. To regenerate it, use **Tools → MToolKit → Knowledge → Compile Markdown Catalog**, select the imported `Documents` directory, and overwrite the sample's `Resources/FoundryKnowledgeCatalog.json`.
