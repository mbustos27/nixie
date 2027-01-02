# The Core tests on Linux

`ui/FluentFin.Core.Tests` runs on Linux as well as on Windows, so work in a cloud container can be checked. On Windows every test
runs. `FluentFin.Tests`, the app and the harness need Windows.

```bash
apt-get install -y dotnet-sdk-10.0
dotnet restore ui/FluentFin.Core.Tests --source https://api.nuget.org/v3/index.json
dotnet test ui/FluentFin.Core.Tests --no-restore
```

A full run takes about 5 minutes on 4 cores. Some tests wait on real time, so a busy container can fail one now and then: run that
test again alone. One that then passes is a flake to fix or report; one that fails again is real.

**Rules for a new test:**

- Build paths with `Path.Combine`, never a literal with `\`. `TestPaths.Native` turns a Windows path in a test's data into this
  system's form.
- A test of what a kept TMDb token does takes `TestTokens.For(settings)`: DPAPI on Windows, a stand-in elsewhere.
- Skip a test only when what it checks is Windows itself, with `[WindowsFact(NeedsWindows....)]` or `[WindowsTheory(...)]`, and add
  its line below. `WindowsOnlyListTests` fails when this list and the attributes differ.

## Skipped off Windows

55 test methods. A pass on Linux says nothing about these: run them on Windows before a release.

| Test | Why |
|---|---|
| `FriendInboxAppTests.The_apps_file_is_protected_for_this_windows_user` | needs Windows: DPAPI encrypts what is kept |
| `ClientNameSignInTests.ASavedSeaglassSignIn_StillDecrypts_AfterTheDataFolderCopy` | needs Windows: DPAPI encrypts what is kept |
| `ExtrasSettingsTests.EverySwitchIsOffByDefault_AndTheMdbListKeyIsKeptEncrypted_AndNeverShownAgain` | needs Windows: DPAPI encrypts what is kept |
| `TmdbTokenTests.ABadToken_IsNotKept_AndBlankClearsIt` | needs Windows: DPAPI encrypts what is kept |
| `TmdbTokenTests.AnotherUsersOrABrokenEntry_ReadsAsNoToken` | needs Windows: DPAPI encrypts what is kept |
| `TmdbTokenTests.TheToken_IsKeptEncrypted_ReadBack_AndSurvivesARestart` | needs Windows: DPAPI encrypts what is kept |
| `SiloProfileSettingsTests.ChangesQueued_AreWrittenForTheirOwnProfile_AfterASwitch_OverOnlyWhatTheyChange` | needs Windows: DPAPI, and the named locks two windows of the app share |
| `SiloProfileSettingsTests.WhileAnotherWindowHoldsTheFile_AChangeDoesNotHoldItsCaller_NorARead` | needs Windows: DPAPI, and the named locks two windows of the app share |
| `SiloTwoWindowsSaveTests.AClockPutBack_BetweenTwoRefreshes_NeverLetsTheSpentPairWin` | needs Windows: DPAPI, and the named locks two windows of the app share |
| `SiloTwoWindowsSaveTests.ASaveWaitsForAnotherWindowsWrite_AndMergesWhatItWrote` | needs Windows: DPAPI, and the named locks two windows of the app share |
| `SiloTwoWindowsSaveTests.ASecondWindowsProfileSwitch_AfterTheFirstRefreshed_KeepsItsProfile_WithTheNewPair` | needs Windows: DPAPI, and the named locks two windows of the app share |
| `SiloTwoWindowsSaveTests.ASecondWindowsSave_AfterTheFirstRefreshed_KeepsTheNewPair_AndTheNextStartSignsInWithIt` | needs Windows: DPAPI, and the named locks two windows of the app share |
| `SiloTwoWindowsSaveTests.TheFirstWindowsLaterSave_NeverTakesBackAnOlderPair_AndANewSignInElsewhereWins` | needs Windows: DPAPI, and the named locks two windows of the app share |
| `SiloTwoWindowsSaveTests.TheReadOfTheSavedPair_WaitsForAnotherWindowsWrite` | needs Windows: DPAPI, and the named locks two windows of the app share |
| `SiloTwoWindowsSaveTests.WithNoSiloPairs_ASaveIsAsBefore_AndAnUnreadablePairOnDiskNeverReplacesMine` | needs Windows: DPAPI, and the named locks two windows of the app share |
| `LocalSettingsServiceTests.ASaveWhoseWriteFailed_IsWrittenWithTheNextSave_NotTakenBackFromTheFile` | needs Windows: a file held open can't be replaced (elsewhere it can) |
| `UpdaterTests.TheOtherWindowLetsGo_JustAfterItsLockRefusedThisOne_TheDownloadGoesOn` | needs Windows: a file held open can't be replaced (elsewhere it can) |
| `StoredDeviceIdTests.AWriteThatFails_LeavesNoTempFile` | needs Windows: a file held open can't be replaced (elsewhere it can) |
| `InstallDeviceIdCurrentTests.TheCurrentId_WithTheFirstSlotHeldByAnAdministratorsWindow_IsTheSecondWindows` | needs Windows: a mutex with an access control list |
| `StoredDeviceIdTests.ASlotThisWindowMayNotOpen_IsTaken_AndTheNextIsClaimed` | needs Windows: a mutex with an access control list |
| `FreezeWatchTests.TheProcessMeter_ReadsRealClocksAndCounters` | needs Windows: calls kernel32.dll |
| `LauncherUpdateHelperTests.AnInstallIsUnderWay_OnlyWhileAHelperOwnsTheMutex` | needs Windows: calls kernel32.dll |
| `MemoryBudgetTests.TheProcessReaders_GiveNumbersForThisProcess` | needs Windows: calls kernel32.dll |
| `LauncherUpdateHelperTests.ANixieThatDoesNotClose_GetsNothingInstalled` | needs Windows: compiles and runs the update helper with .NET Framework's csc.exe |
| `LauncherUpdateHelperTests.ARetry_KeepsTheLastTrysLog_AsInstallPrevious_ReplacingAnOlderOne` | needs Windows: compiles and runs the update helper with .NET Framework's csc.exe |
| `LauncherUpdateHelperTests.AReusedProcessId_IsNotWaitedOn` | needs Windows: compiles and runs the update helper with .NET Framework's csc.exe |
| `LauncherUpdateHelperTests.InstallingAsNixieCloses_IsQuiet_AndOpensNothing_UnlessANixieStartedMeanwhileAskedForIt` | needs Windows: compiles and runs the update helper with .NET Framework's csc.exe |
| `LauncherUpdateHelperTests.OneHelperAtATime_AndBadArguments_InstallNothing` | needs Windows: compiles and runs the update helper with .NET Framework's csc.exe |
| `LauncherUpdateHelperTests.TheHelper_HoldsItsProgramFoldersMutex_SoThatFoldersStartEnds_WhateverItsDataFolder` | needs Windows: compiles and runs the update helper with .NET Framework's csc.exe |
| `LauncherUpdateHelperTests.TheHelper_WaitsForNixieToEnd_InstallsWithALog_WritesTheResult_AndReopensNixieWithItsArguments` | needs Windows: compiles and runs the update helper with .NET Framework's csc.exe |
| `LauncherUpdateHelperTests.TheReleaseBuild_RunsOnlyWindowsMsiexec` | needs Windows: compiles and runs the update helper with .NET Framework's csc.exe |
| `InstallDeviceIdCurrentTests.AClosingWindowsSlot_IsWaitedFor_AtMostTheBound_AndARunningWindowsNotAtAll` | needs Windows: named events between two windows of the app |
| `InstallDeviceIdCurrentTests.ADuplicateKey_StillGivesEachWindowItsSlot_AndTheFileIsRepaired` | needs Windows: named events between two windows of the app |
| `InstallDeviceIdCurrentTests.TheCurrentId_WhileTheLastWindowSendsItsLastReports_WaitsForItsSlot` | needs Windows: named events between two windows of the app |
| `RunDevDataFolderTests.ByDefault_TheDevBuildGetsItsOwnDataFolder_NotTheInstalledCopys` | needs Windows: runs a script in Windows PowerShell (powershell.exe) |
| `RunDevDataFolderTests.DataDir_ADriveRoot_StaysTheRoot` | needs Windows: runs a script in Windows PowerShell (powershell.exe) |
| `RunDevDataFolderTests.DataDir_IsPassedInFull_WithNoTrailingBackslash` | needs Windows: runs a script in Windows PowerShell (powershell.exe) |
| `RunDevDataFolderTests.SharedData_LeavesTheVariableOutOfNixiesEnvironment_AndTheShellKeepsIt` | needs Windows: runs a script in Windows PowerShell (powershell.exe) |
| `RunDevDataFolderTests.SharedData_StartsOnTheInstalledCopysFolder_OnlyWhenAskedFor` | needs Windows: runs a script in Windows PowerShell (powershell.exe) |
| `RunDevDataFolderTests.TheSelfTest_IsOnTheSameOwnFolder` | needs Windows: runs a script in Windows PowerShell (powershell.exe) |
| `RunDevDataFolderTests.TheVariable_IsLeftToNixie_AndNamedAsTheDataFolder` | needs Windows: runs a script in Windows PowerShell (powershell.exe) |
| `TestWaitsTests.AProgramThatDoesNotEnd_FailsTheTestAtItsLimit` | needs Windows: runs a script in Windows PowerShell (powershell.exe) |
| `TestWaitsTests.AProgramThatFillsItsErrorOutputFirst_IsReadToItsEnd` | needs Windows: runs a script in Windows PowerShell (powershell.exe) |
| `TmdbTokenBuildTests.RequireAppTmdbToken_RefusesABuildWithoutIt` | needs Windows: runs a script in Windows PowerShell (powershell.exe) |
| `TmdbTokenBuildTests.ThePublishVariable_IsSetForTheBlockAlone_AndTakenAwayAfter_EvenOnAFailure` | needs Windows: runs a script in Windows PowerShell (powershell.exe) |
| `TmdbTokenBuildTests.ThePublishsGeneratedCopies_AreDeleted` | needs Windows: runs a script in Windows PowerShell (powershell.exe) |
| `TmdbTokenBuildTests.WithTheToken_TheBuildSaysAppToken_AndNothingMore` | needs Windows: runs a script in Windows PowerShell (powershell.exe) |
| `TmdbTokenBuildTests.WithoutAGoodToken_TheBuildSaysNoAppToken_NeverTheValue` | needs Windows: runs a script in Windows PowerShell (powershell.exe) |
| `TraktClientIdBuildTests.AValueNotShapedLikeAClientId_IsLeftOut_AndNotPrinted` | needs Windows: runs a script in Windows PowerShell (powershell.exe) |
| `TraktClientIdBuildTests.RequireProductionTraktId_RefusesTheDevelopmentFallback_AndNone_NeverNamingTheValue` | needs Windows: runs a script in Windows PowerShell (powershell.exe) |
| `TraktClientIdBuildTests.TheLiveChecksVariable_IsTheFallback` | needs Windows: runs a script in Windows PowerShell (powershell.exe) |
| `TraktClientIdBuildTests.ThePublishVariable_IsSetForTheBlockAlone_AndTakenAwayAfter_EvenOnAFailure` | needs Windows: runs a script in Windows PowerShell (powershell.exe) |
| `TraktClientIdBuildTests.ThePublishsGeneratedCopies_AreDeleted_AndNothingElse` | needs Windows: runs a script in Windows PowerShell (powershell.exe) |
| `TraktClientIdBuildTests.TheReleaseVariable_WinsOverTheLiveChecks_AndOnlyItsNameIsPrinted` | needs Windows: runs a script in Windows PowerShell (powershell.exe) |
| `TraktClientIdBuildTests.WithoutOne_TheBuildSaysTraktIsNotAvailable` | needs Windows: runs a script in Windows PowerShell (powershell.exe) |
