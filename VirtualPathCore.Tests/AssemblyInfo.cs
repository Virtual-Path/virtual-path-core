using Xunit;

// The editor tests share process-wide state (UndoRedoManager.Instance and the
// RecordingEnabled switch, which ReplaceSceneCommand and the scene generator
// temporarily toggle). Running test classes in parallel lets one class record
// onto another class's undo stack, which made
// EditorRegressionTests.TransformAndMaterialChanges_ShouldBeUndoable flaky.
// The whole suite runs in about a second, so run it sequentially.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
