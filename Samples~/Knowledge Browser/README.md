# Knowledge Workshop

Import the **Knowledge Browser** sample from MToolKit in the Unity Package Manager. The sample needs the normal MToolKit dependencies, including TextMesh Pro, the Input System, VContainer, MessagePipe, UniTask, and Easy Save. It uses the existing sandbox's dependencies and is also usable in a configured MToolKit project.

Select **Tools → MToolKit → Knowledge → Open Workshop Demo** and enter Play Mode.
If **File → Scene Autoload → Load Default Scene On Play** is enabled for another project, turn it off for this session so Play Mode opens the Workshop scene.

- Open **Pause menu → Knowledge** and browse or search for iron. Close Knowledge and resume the workshop.
- Open **Entity inspector → Workshop shears**. Read the authored description, generated properties and table. In the material comparison, select Iron, Steel and Bronze. Follow their links or open the manufacturing recipe and use Back to return to the inspector. Select **Update mechanical density**, reopen shears and compare the iron value. The authored description comes from the same document.
- Open **Foundry notes collection** before collecting anything. The undiscovered members appear as anonymous progress.
- Collect the foundry log, open it through the collection, and read it. Return to the workshop and select **Study furnace temperature**. Reopen the log to read the newly revealed section.
- Select **Save progress**, reset current progress, then **Restore saved progress**. Return to the collection to verify progress, read state and revealed sections.
- In **Workshop archive**, open **Workshop Library collection** before collecting items. Choose **Collect and read journal**, turn its pages, close it, then reopen it in the reader or select **Review journal in Knowledge** for continuous reading. Save, reset and restore to verify that the collection progress survives.
- Choose **Collect foundry recording** in the archive. The transcript remains readable while audio loads or plays. Try Play, Pause, Resume, seek and Stop. On a supported codec, play the illustrated bench-shears clip. The retired reel has an intentionally missing asset key and a full text alternative. Closing the entry stops playback.
- At the **Instruction desk**, choose **Complete a practice cut** to show the informational pages. Skip the first page, replay the same document, advance a page, and skip again. Try **Show safety reminder** and **Review instructions in Knowledge**. These actions leave the underlying instructions available.
- Choose **Switch article locale** in the inspector to select the Spanish or English entry variant when both locales are installed in Unity Localization.
- Use **Text size** in the Knowledge toolbar and narrow the Game View to see stacked table cells. Use the project's Input System UI actions to move among search, controls and content. Back returns to the opener when internal history is exhausted.

The sample stores its progress under the Knowledge Workshop save directory and uses a single named demo profile and save slot. The compiled catalog lives in Resources. To regenerate it, use **Tools → MToolKit → Knowledge → Compile Markdown Catalog**, select the imported `Documents` directory, and overwrite the sample's `Resources/FoundryKnowledgeCatalog.json`.

The same folder can be compiled and validated without Unity using the [Knowledge tooling](../../Documentation~/Knowledge/Tooling.md) in the package checkout. The sample's audio and video files are original demonstration assets.
