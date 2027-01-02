using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Xml.Serialization;
using System.Threading.Tasks;
using UILayout;
using SongFormat;
using AudioPlugSharp;
using System.Numerics;

namespace ChartPlayer
{
    public class SongPlayerInterface : Dock
    {
        public static SongPlayerInterface Instance { get; private set; }

        public enum ELoopState { Inactive, PlayingLoop, LoopRecap, LoopPreRoll }

        public ELoopState loopState = ELoopState.Inactive;
        public long recapStartTimestamp = 0;
        public bool recapPaused = false;
        public long recapPausedElapsedTicks = 0;
        public LoopPassSnapshot activeRecapSnapshot = null;
        public float? lastLoopPassAccuracy = null;

        public float LoopMarkerStartSecond { get; set; } = -1;
        public float LoopMarkerEndSecond { get; set; } = -1;

        SongListDisplay songList = new SongListDisplay();
        SongIndex songIndex;

        SongPlayer songPlayer;
        SongIndexEntry currentSong;
        ESongInstrumentType currentInstrumentType;
        string currentPartName;
        string currentAudioName;
        SongSectionInterface sectionInterface;
        ImageElement waveFormDisplay;
        WaveFormRenderer waveFormRenderer;
        SongPlayerSettingsInterface settingsInterface;
        SongVoiceControl voiceControl;

        AudioLevelDisplay inputLevelDisplay;
        Frame tunerWrapper;
        TextButton tunerButton;
        TunerInterface tunerInterface;

        SongData songData;
        VocalDisplay vocalText;

        TextBlock songNameText;
        TextBlock songArtistText;
        TextBlock songInstrumentText;

        TextButton speedButton;
        Slider speedSlider;

        Frame tuningInterface;
        TextBlock tuningText;

        TextToggleButton hideNotesButton;

        UIElementWrapper scoreTextWrapper;
        StringBuilderTextBlock scoreText;
        int lastTotalNotes = -1;
        int lastDetectedNotes = -1;

        const float RecapBarWidth = 320f;
        Frame recapOverlay;
        TextBlock recapScoreText;
        TextBlock recapDeltaText;
        TextBlock recapBreakdownText;
        UIElement recapProgressFill;
        TextButton recapHoldButton;
        bool lastScoreWasLoopWindow = false;

        Frame endSongOverlay;
        TextBlock endSongScoreText;
        TextBlock endSongNextText;
        UIElement endSongProgressFill;
        TextButton endSongHoldButton;

        SongIndexEntry queuedNextSong = null;
        string queuedNextPartName = null;
        readonly Random endSongRandom = new Random();

        List<(SongIndexEntry entry, string partName)> cachedSameTuningSongs = null;
        string cachedTuningKey = null;
        bool endSongSkipFirstTick = false;
        long endSongStartTimestamp = 0;
        bool endSongPaused = false;
        long endSongPausedElapsedTicks = 0;

        bool endMenuShown = false;
        EndSongDialog endMenu;

        bool needSeek = false;
        float seekSecs = 0;

        UIElementWrapper playTimeTextWrapper;
        StringBuilderTextBlock playTimeText;

        int currentMinute = 0;
        int currentSecond = 0;

        TextBlock songLengthText;

        Frame bpmInterface;
        StringBuilderTextBlock bpmText;
        float lastBPM = 0;

        int songBPM = 0;

        Slider playTimeSlider;

        ImageToggleButton pauseButton;

        string globalSaveFolder;
        string globalOptionsFile;

        string songBasePath = null;
        VerticalStack topStack;
        VerticalStack bottomVstack;

        public SongPlayerInterface()
        {
            Instance = this;

            globalSaveFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ChartPlayer");
            globalOptionsFile = Path.Combine(globalSaveFolder, "DefaultOptions.xml");

            if (!Directory.Exists(globalSaveFolder))
            {
                try
                {
                    Directory.CreateDirectory(globalSaveFolder);
                }
                catch { }
            }

            if (ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings == null)
            {
                ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings = LoadDefaultOptions();
            }

            if (!string.IsNullOrEmpty(ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.SongListSortColumn))
            {
                songList.SetCurrentInstrument(ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.CurrentInstrument);
                songList.SongList.SetSortColumn(ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.SongListSortColumn);
                songList.SetSortDirection(ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.SongListSortReversed);
            }

            ChartPlayerGame.Instance.Scale = ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.InterfaceSize;

            if (!string.IsNullOrEmpty(ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.DrumMidiMapName))
            {
                try
                {
                    var map = DrumMidiDeviceConfiguration.LoadFromXml(
                        Path.Combine(MidiEditor.ConfigPath, "MidiMaps", ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.DrumMidiMapName + ".xml"));

                    if (map != null)
                        DrumMidiDeviceConfiguration.CurrentMap = map;
                }
                catch { }
            }

            settingsInterface = new SongPlayerSettingsInterface(ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings) { ApplyAction = ApplySettings };

            songBasePath = ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.SongPath;

            songIndex = new SongIndex(songBasePath, forceRescan: false);

            songList.SetSongIndex(songIndex);

            topStack = new VerticalStack()
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Top,
                AbsorbAllInput = true
            };
            Children.Add(topStack);

            Dock topDock = new Dock()
            {
                HorizontalAlignment = EHorizontalAlignment.Center,
                VerticalAlignment = EVerticalAlignment.Top
            };
            topStack.Children.Add(topDock);

            waveFormRenderer = new WaveFormRenderer(512, 64);

            waveFormDisplay = new ImageElement(waveFormRenderer.Image)
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Stretch,
            };
            topDock.Children.Add(waveFormDisplay);

            sectionInterface = new SongSectionInterface()
            {
                HorizontalAlignment = EHorizontalAlignment.Center,
                VerticalAlignment = EVerticalAlignment.Top,
                Padding = new LayoutPadding(0, 5)
            };
            topDock.Children.Add(sectionInterface);

            vocalText = new VocalDisplay()
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                Margin = new LayoutPadding(20, 5)
            };
            topStack.Children.Add(vocalText);

            bottomVstack = new VerticalStack()
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Bottom,
                Padding = 5
            };
            Children.Add(bottomVstack);

            recapOverlay = new Frame
            {
                HorizontalAlignment = EHorizontalAlignment.Center,
                VerticalAlignment = EVerticalAlignment.Center,
                Visible = false,
                AbsorbAllInput = true,
                ContentPadding = new LayoutPadding(20)
            };
            Children.Add(recapOverlay);

            VerticalStack recapContent = new VerticalStack
            {
                ChildSpacing = 10,
                BackgroundColor = UIColor.Black.MultiplyAlpha(0.85f),
                Padding = new LayoutPadding(16)
            };
            recapContent.Children.Add(new TextBlock("Loop Pass Recap") { HorizontalAlignment = EHorizontalAlignment.Center });
            recapScoreText = new TextBlock() { HorizontalAlignment = EHorizontalAlignment.Center };
            recapContent.Children.Add(recapScoreText);
            recapDeltaText = new TextBlock() { HorizontalAlignment = EHorizontalAlignment.Center, Visible = false };
            recapContent.Children.Add(recapDeltaText);
            recapBreakdownText = new TextBlock() { HorizontalAlignment = EHorizontalAlignment.Center };
            recapContent.Children.Add(recapBreakdownText);

            Dock recapTrack = new Dock
            {
                DesiredWidth = RecapBarWidth,
                DesiredHeight = 8,
                BackgroundColor = UIColor.White.MultiplyAlpha(0.2f),
                HorizontalAlignment = EHorizontalAlignment.Center
            };
            recapProgressFill = new UIElement
            {
                DesiredWidth = RecapBarWidth,
                DesiredHeight = 8,
                HorizontalAlignment = EHorizontalAlignment.Left,
                VerticalAlignment = EVerticalAlignment.Stretch,
                BackgroundColor = UIColor.Orange
            };
            recapTrack.Children.Add(recapProgressFill);
            recapContent.Children.Add(recapTrack);

            HorizontalStack recapButtons = new HorizontalStack
            {
                ChildSpacing = 8,
                HorizontalAlignment = EHorizontalAlignment.Center
            };
            recapButtons.Children.Add(new TextButton("Skip (Space)") { ClickAction = EnterLoopPreRoll });
            recapHoldButton = new TextButton("Hold (H)") { ClickAction = ToggleRecapHold };
            recapButtons.Children.Add(recapHoldButton);
            recapButtons.Children.Add(new TextButton("Exit (Esc)") { ClickAction = ExitLoopFromRecap });
            recapContent.Children.Add(recapButtons);

            recapOverlay.Content = recapContent;

            endSongOverlay = new Frame
            {
                HorizontalAlignment = EHorizontalAlignment.Center,
                VerticalAlignment = EVerticalAlignment.Center,
                Visible = false,
                AbsorbAllInput = true,
                ContentPadding = new LayoutPadding(20)
            };
            Children.Add(endSongOverlay);

            VerticalStack endSongContent = new VerticalStack
            {
                ChildSpacing = 10,
                BackgroundColor = UIColor.Black.MultiplyAlpha(0.85f),
                Padding = new LayoutPadding(16)
            };
            endSongContent.Children.Add(new TextBlock("Song Complete") { HorizontalAlignment = EHorizontalAlignment.Center });
            endSongScoreText = new TextBlock() { HorizontalAlignment = EHorizontalAlignment.Center };
            endSongContent.Children.Add(endSongScoreText);
            endSongNextText = new TextBlock() { HorizontalAlignment = EHorizontalAlignment.Center };
            endSongContent.Children.Add(endSongNextText);

            Dock endSongTrack = new Dock
            {
                DesiredWidth = RecapBarWidth,
                DesiredHeight = 8,
                BackgroundColor = UIColor.White.MultiplyAlpha(0.2f),
                HorizontalAlignment = EHorizontalAlignment.Center
            };
            endSongProgressFill = new UIElement
            {
                DesiredWidth = RecapBarWidth,
                DesiredHeight = 8,
                HorizontalAlignment = EHorizontalAlignment.Left,
                VerticalAlignment = EVerticalAlignment.Stretch,
                BackgroundColor = UIColor.Orange
            };
            endSongTrack.Children.Add(endSongProgressFill);
            endSongContent.Children.Add(endSongTrack);

            HorizontalStack endSongButtons = new HorizontalStack
            {
                ChildSpacing = 8,
                HorizontalAlignment = EHorizontalAlignment.Center
            };
            endSongButtons.Children.Add(new TextButton("Play Next (Space)") { ClickAction = PlayQueuedNextSong });
            endSongHoldButton = new TextButton("Hold (H)") { ClickAction = ToggleEndSongHold };
            endSongButtons.Children.Add(endSongHoldButton);
            endSongButtons.Children.Add(new TextButton("Next Random") { ClickAction = ShuffleNextSong });
            endSongButtons.Children.Add(new TextButton("Replay") { ClickAction = ReplaySong });
            endSongButtons.Children.Add(new TextButton("Songs (Esc)") { ClickAction = QuitSong });
            endSongContent.Children.Add(endSongButtons);

            endSongOverlay.Content = endSongContent;

            Dock tunerInfoDock = new Dock()
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
            };
            bottomVstack.Children.Add(tunerInfoDock);

            tunerWrapper = new Frame
            {
                HorizontalAlignment = EHorizontalAlignment.Left,
                VerticalAlignment = EVerticalAlignment.Bottom,
                Visible = false
            };
            tunerInfoDock.Children.Add(tunerWrapper);

            HorizontalStack tunerLevelStack = new HorizontalStack()
            {
                ChildSpacing = 5
            };
            tunerWrapper.Content = tunerLevelStack;

            inputLevelDisplay = new AudioLevelDisplay();
            tunerLevelStack.Children.Add(inputLevelDisplay);

            tunerInterface = new TunerInterface();
            tunerLevelStack.Children.Add(tunerInterface);

            VerticalStack songInfoStack = new VerticalStack()
            {
                BackgroundColor = UIColor.Black.MultiplyAlpha(0.5f),
                Margin = new LayoutPadding(20, 0, 0, 0),
                Padding = new LayoutPadding(10),
                HorizontalAlignment = EHorizontalAlignment.Right,
                VerticalAlignment = EVerticalAlignment.Bottom,
                ChildSpacing = 2,
                AbsorbAllInput = true
            };
            tunerInfoDock.Children.Add(songInfoStack);

            songNameText = new TextBlock();
            songInfoStack.Children.Add(songNameText);

            songArtistText = new TextBlock();
            songInfoStack.Children.Add(songArtistText);

            songInstrumentText = new TextBlock();
            songInfoStack.Children.Add(songInstrumentText);

            HorizontalStack bottomStack = new HorizontalStack()
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Bottom,
            };
            bottomVstack.Children.Add(bottomStack);

            HorizontalStack bottomHorizontalStack = new HorizontalStack()
            {
                BackgroundColor = UIColor.Black.MultiplyAlpha(0.5f),
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Bottom,
                ChildSpacing = 2,
                AbsorbAllInput = true
            };
            bottomStack.Children.Add(bottomHorizontalStack);

            Frame leftButtonWrapper = new Frame
            {
                VerticalAlignment = EVerticalAlignment.Stretch
            };
            bottomHorizontalStack.Children.Add(leftButtonWrapper);

            HorizontalStack leftButtonStack = new HorizontalStack()
            {
                ChildSpacing = 2
            };
            leftButtonWrapper.Content = leftButtonStack;

            hideNotesButton = new TextToggleButton("Notes", "Notes")
            {
                VerticalAlignment = EVerticalAlignment.Stretch,
                ClickAction = ToggleNotes
            };
            leftButtonStack.Children.Add(hideNotesButton);

            leftButtonStack.Children.Add(tunerButton = new TextButton("Tuner")
            {
                Visible = false,
                ClickAction = delegate ()
                {
                    tunerWrapper.Visible = !tunerWrapper.Visible;
                    UpdateContentLayout();
                }
            });

            leftButtonStack.Children.Add(speedButton = new ("100%")
            {
                VerticalAlignment = EVerticalAlignment.Center,
                ClickAction = delegate
                {
                    Layout.Current.ShowPopup(new PopupWrapper(speedSlider), new System.Numerics.Vector2(speedButton.ContentBounds.Left, bottomHorizontalStack.ContentBounds.Top));
                }
            });

            // 50% at the bottom to 100% at the top
            speedSlider = new Slider(vertical: true)
            {
                DesiredHeight = 100,
                Value = 1,
                DefaultValue = 1
            };

            speedSlider.ValueChanged = delegate
            {
                SpeedChanged((float)speedSlider.Value);
            };

            tuningInterface = new Frame
            {
                VerticalAlignment = EVerticalAlignment.Stretch
            };
            bottomHorizontalStack.Children.Add(tuningInterface);

            HorizontalStack tuningStack = new HorizontalStack()
            {
                VerticalAlignment = EVerticalAlignment.Stretch
            };
            tuningInterface.Content = tuningStack;

            tuningStack.Children.Add(new TextButton("-")
            {
                ClickAction = delegate
                {
                    if (songPlayer != null)
                    {
                        SetPitchShift(songPlayer.PitchShiftSemitones - 1);
                    }
                }
            });

            tuningStack.Children.Add(new UIElementWrapper
            {
                Child = tuningText = new TextBlock("0")
                {
                    HorizontalAlignment = EHorizontalAlignment.Center,
                    VerticalAlignment = EVerticalAlignment.Center
                },
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Stretch,
                DesiredWidth = 40
            });

            tuningStack.Children.Add(new TextButton("+")
            {
                ClickAction = delegate
                {
                    if (songPlayer != null)
                    {
                        SetPitchShift(songPlayer.PitchShiftSemitones + 1);
                    }
                }
            });

            bpmInterface = new Frame
            {
                VerticalAlignment = EVerticalAlignment.Stretch
            };
            bottomHorizontalStack.Children.Add(bpmInterface);

            HorizontalStack bpmStack = new HorizontalStack()
            {
                VerticalAlignment = EVerticalAlignment.Stretch
            };
            bpmInterface.Content = bpmStack;

            bpmStack.Children.Add(bpmText = new StringBuilderTextBlock("BPM:")
            {
                DesiredWidth = 170,
                VerticalAlignment = EVerticalAlignment.Center
            });

            Frame scoreInterface = new Frame
            {
                VerticalAlignment = EVerticalAlignment.Stretch
            };
            bottomHorizontalStack.Children.Add(scoreInterface);

            HorizontalStack scoreStack = new HorizontalStack()
            {
                VerticalAlignment = EVerticalAlignment.Stretch,
                DesiredWidth = 210,
                ChildSpacing = 10
            };
            scoreInterface.Content = scoreStack;

            scoreTextWrapper = new UIElementWrapper()
            {
                VerticalAlignment = EVerticalAlignment.Center,
                HorizontalAlignment = EHorizontalAlignment.Stretch
            };
            scoreStack.Children.Add(scoreTextWrapper);

            scoreText = new StringBuilderTextBlock("0/0")
            {
                HorizontalAlignment = EHorizontalAlignment.Center,
                VerticalAlignment = EVerticalAlignment.Center,
            };
            scoreTextWrapper.Child = scoreText;

            Frame playTimeInterface = new Frame
            {
                VerticalAlignment = EVerticalAlignment.Stretch,
                HorizontalAlignment = EHorizontalAlignment.Stretch
            };
            bottomHorizontalStack.Children.Add(playTimeInterface);

            HorizontalStack playTimeStack = new HorizontalStack()
            {
                VerticalAlignment = EVerticalAlignment.Stretch,
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                ChildSpacing = 5
            };
            playTimeInterface.Content = playTimeStack;

            var rewindButton = new ImageButton(Icons.Restart)
            {
                VerticalAlignment = EVerticalAlignment.Center,
                ClickAction = delegate
                {
                    if (songPlayer != null)
                    {
                        songPlayer.SeekTime(0);
                    }
                }
            };

            // More room around the icon than an image button's frame gives, closer to the text buttons
            LayoutPadding transportPadding = new LayoutPadding(10, 6);

            rewindButton.Frame.ContentPadding = transportPadding;
            playTimeStack.Children.Add(rewindButton);

            pauseButton = new ImageToggleButton(Icons.Play, Icons.Pause)
            {
                VerticalAlignment = EVerticalAlignment.Center,
                ClickAction = TogglePaused
            };

            pauseButton.Frame.ContentPadding = transportPadding;
            playTimeStack.Children.Add(pauseButton);

            playTimeTextWrapper = new UIElementWrapper()
            {
                VerticalAlignment = EVerticalAlignment.Stretch,
                DesiredWidth = 80
            };
            playTimeStack.Children.Add(playTimeTextWrapper);

            playTimeText = new StringBuilderTextBlock("0:00")
            {
                HorizontalAlignment = EHorizontalAlignment.Center,
                VerticalAlignment = EVerticalAlignment.Center,
            };
            playTimeTextWrapper.Child = playTimeText;

            playTimeSlider = new Slider()
            {
                Value = 0,
                DefaultValue = 0
            };

            playTimeSlider.ValueChanged = delegate
            {
                PlayTimeChanged((float)playTimeSlider.Value);
            };

            playTimeStack.Children.Add(playTimeSlider);

            playTimeStack.Children.Add(songLengthText = new TextBlock("0:00") { VerticalAlignment = EVerticalAlignment.Center });

            voiceControl = new SongVoiceControl(this, songList);

            // No song is loaded yet: keep the player chrome hidden until one is chosen
            if (topStack != null) topStack.Visible = false;
            if (bottomVstack != null) bottomVstack.Visible = false;

            ShowSongs();
        }

        public void UpdateVoiceControl(float secondsElapsed)
        {
            voiceControl.Update(secondsElapsed);
        }

        public void ShowSongs()
        {
            if (topStack != null) topStack.Visible = false;
            if (bottomVstack != null) bottomVstack.Visible = false;

            if (songIndex.Songs.Count == 0)
            {
                Logger.Log("No songs found - rescanning");

                RescanSongIndex();
                
                if (songIndex.Songs.Count == 0)
                    ChartPlayerGame.Instance.ShowContinuePopup("No songs found.\n\nMake sure you have configured your Song Path in \"Options\".");

                return;
            }

            ChartPlayerGame.Instance.Plugin.IsMouseVisible = true;

            songList.ResetSongSelection();
            Layout.Current.ShowPopup(songList);
        }

        public void ShowOptions()
        {
            ChartPlayerGame.Instance.Plugin.IsMouseVisible = true;

            if (songPlayer != null && !songPlayer.Paused)
            {
                TogglePaused();
            }

            Layout.Current.ShowPopup(settingsInterface);
        }

        void ToggleNotes()
        {
            if ((ChartPlayerGame.Instance.Scene3D as FretPlayerScene3D) != null)
            {
                (ChartPlayerGame.Instance.Scene3D as FretPlayerScene3D).DisplayNotes = !hideNotesButton.IsPressed;
            }
        }

        void PlayTimeChanged(float newPlayPercent)
        {
            CancelLoopRecap();
            if (songPlayer != null)
            {
                SeekTime(songPlayer.SongLengthSeconds * newPlayPercent);
            }
        }

        void SpeedChanged(float newSpeed)
        {
            newSpeed = 0.5f + (newSpeed * 0.5f);

            if (songPlayer != null)
            {
                songPlayer.SetPlaybackSpeed(newSpeed);
            }

            string speedText = (newSpeed * 100).ToString("0") + "%";

            // "100%" and "75%" differ in width, which moves the bar's other controls
            if (speedText != speedButton.Text)
            {
                speedButton.Text = speedText;

                UpdateContentLayout();
            }
        }

        void SetPitchShift(double pitchShift)
        {
            pitchShift = Math.Clamp(pitchShift, -12, 12);

            songPlayer.SetPitchShiftSemitones(pitchShift);

            tuningText.Text = ((int)pitchShift).ToString();
            tuningInterface.UpdateContentLayout();
        }

        // The tuning shift CC last sent (its channel, controller and value for no shift): set back to no shift when the
        // setting is turned off or the CC moves
        (int Channel, int Controller, int NoShiftValue)? sentTuningShift = null;

        // Sends the guitar's shift for the loaded song (none without one) when re-tuning by shifting the guitar
        void UpdateTuningShift()
        {
            ChartPlayerPlugin plugin = ChartPlayerGame.Instance.Plugin;
            SongPlayerSettings settings = plugin.ChartPlayerSaveState.SongPlayerSettings;

            int channel = settings.TuningMidiChannel - 1;
            int controller = settings.TuningMidiCC;

            if (sentTuningShift is { } sent)
            {
                if (!settings.TuningShiftByMidi || (sent.Channel != channel) || (sent.Controller != controller))
                {
                    plugin.SendMidiCC(sent.Channel, sent.Controller, sent.NoShiftValue);

                    sentTuningShift = null;
                }
            }

            if (!settings.TuningShiftByMidi)
                return;

            int semitones = (songPlayer != null) ? songPlayer.GuitarShiftSemitones : 0;

            plugin.SendMidiCC(channel, controller, settings.GetTuningMidiValue(semitones));

            sentTuningShift = (channel, controller, settings.GetTuningMidiValue(0));
        }

        public void RescanSongIndex()
        {
            try
            {
                songIndex = new SongIndex(songBasePath, forceRescan: true);

                songList.SetSongIndex(songIndex);
            }
            catch (Exception ex)
            {
                Logger.Log("Error scanning songs: " + ex.ToString());
            }
        }

        public SongPlayerSettings LoadDefaultOptions()
        {
            SongPlayerSettings settings = null;

            if (File.Exists(globalOptionsFile))
            {
                try
                {
                    XmlSerializer serializer = new XmlSerializer(typeof(SongPlayerSettings));

                    using (Stream inputStream = File.OpenRead(globalOptionsFile))
                    {
                        settings = serializer.Deserialize(inputStream) as SongPlayerSettings;
                    }
                }
                catch
                {

                }
            }

            if (settings == null)
            {
                settings = new SongPlayerSettings();
                settings.VisualEffects = VisualEffectStack.NormalizeConfigs(settings.VisualEffects);
                SaveDefaultOptions(settings);
            }
            else
            {
                settings.VisualEffects = VisualEffectStack.NormalizeConfigs(settings.VisualEffects);
            }

            return settings;
        }

        public void SaveDefaultOptions(SongPlayerSettings settings)
        {
            settings.VisualEffects = VisualEffectStack.NormalizeConfigs(settings.VisualEffects);
            XmlSerializer serializer = new XmlSerializer(typeof(SongPlayerSettings));

            try
            {
                using (Stream outputStream = File.Create(globalOptionsFile))
                {
                    serializer.Serialize(outputStream, settings);
                }
            }
            catch { }
        }

        public void Exit()
        {
            voiceControl?.Stop(); // null if this failed while being made

            if (ChartPlayerGame.Instance.Scene3D != null)
            {
                ChartPlayerGame.Instance.Scene3D.Stop();
                ChartPlayerGame.Instance.Scene3D.Dispose();
                ChartPlayerGame.Instance.Scene3D = null;
            }
        }

        public void ResizeScreen()
        {
        }

        /// <summary>audioName: the SongAudioVersion to play, or null for the default</summary>
        public void SetSong(SongIndexEntry song, ESongInstrumentType instrumentType, string partName, string audioName = null)
        {
            LoadSong(song, instrumentType, partName, audioName, previous: null);
        }

        /// <summary>
        /// Loads the current song again, where it was: for what only takes effect on load (a new sample rate, the
        /// tuning mode, muted stems).
        /// </summary>
        public void ReloadSong()
        {
            if ((currentSong == null) || (songPlayer == null))
                return;

            LoadSong(currentSong, currentInstrumentType, currentPartName, currentAudioName, previous: songPlayer);
        }

        // With a previous player, a reload: its position, pause and pitch shift carry over, and it isn't counted as a play
        void LoadSong(SongIndexEntry song, ESongInstrumentType instrumentType, string partName, string audioName, SongPlayer previous)
        {
            if (topStack != null) topStack.Visible = true;
            if (bottomVstack != null) bottomVstack.Visible = true;

            HideEndSongMenu();

            currentSong = song;
            currentInstrumentType = instrumentType;
            currentPartName = partName;
            currentAudioName = audioName;

            ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.CurrentInstrument = songList.CurrentInstrument;
            ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.SongListSortColumn = (songList.SongList.CurrentSortColumn != null) ? songList.SongList.CurrentSortColumn.DisplayName : null;
            ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.SongListSortReversed = songList.SongList.CurrentSortReverse;

            try
            {
                string songPath = songIndex.GetSongPath(song);

                using (Stream songStream = File.OpenRead(Path.Combine(songPath, "song.json")))
                {
                    songData = JsonSerializer.Deserialize<SongData>(songStream, SerializationUtil.CondensedSerializerOptions);
                }

                SongInstrumentPart part = null;

                if (!string.IsNullOrEmpty(partName))
                {
                    part = songData.InstrumentParts.Where(p => p.InstrumentName == partName).FirstOrDefault();
                }
                else
                {
                    part = songData.InstrumentParts.OrderBy(p => p.InstrumentName).Where(p => p.InstrumentType == instrumentType).FirstOrDefault();
                }

                List<SongAudioVersion> audioVersions = SongAudioVersion.GetVersions(songPath, songData, part);

                SongAudioVersion audioVersion = audioVersions.FirstOrDefault(v => v.Name == audioName) ?? SongAudioVersion.GetDefault(audioVersions);

                songPlayer = new SongPlayer();

                songPlayer.BasePath = songIndex.BasePath;
                songPlayer.SetPlaybackSampleRate(ChartPlayerGame.Instance.Plugin.Host.SampleRate);
                SpeedChanged((float)speedSlider.Value);
                songPlayer.SongTuningMode = ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.SongTuningMode;
                songPlayer.MutePartStems = ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.MutePartStems;
                songPlayer.ShiftGuitar = ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.TuningShiftByMidi;
                SetPitchShift((previous != null) ? previous.PitchShiftSemitones : 0);

                songPlayer.SetSong(songPath, songData, part, audioVersion);

                // Cache same-tuning candidates off the render thread.
                string tuningKey = currentInstrumentType.ToString() + "|" + ((songPlayer.SongInstrumentPart?.Tuning?.StringSemitoneOffsets != null)
                    ? string.Join(",", songPlayer.SongInstrumentPart.Tuning.StringSemitoneOffsets)
                    : ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.SongTuningMode.ToString());
                cachedTuningKey = tuningKey;
                List<SongIndexEntry> snapshotSongs = songIndex.Songs.ToList();
                SongIndexEntry current = song;
                ESongInstrumentType instType = currentInstrumentType;
                Task.Run(() =>
                {
                    try
                    {
                        var list = new List<(SongIndexEntry entry, string partName)>();
                        foreach (var entry in snapshotSongs)
                        {
                            if (entry == current)
                                continue;
                            string sp = songIndex.GetSongPath(entry);
                            SongData sd = null;
                            try
                            {
                                using (Stream songStream = File.OpenRead(Path.Combine(sp, "song.json")))
                                {
                                    sd = JsonSerializer.Deserialize<SongData>(songStream, SerializationUtil.CondensedSerializerOptions);
                                }
                            }
                            catch
                            {
                                continue;
                            }
                            if (sd == null || sd.InstrumentParts == null)
                                continue;
                            foreach (var p in sd.InstrumentParts)
                            {
                                if (p.InstrumentType != instType)
                                    continue;
                                bool match = false;
                                List<int> activeOffsets = songPlayer?.SongInstrumentPart?.Tuning?.StringSemitoneOffsets;
                                if (activeOffsets != null)
                                {
                                    match = p.Tuning?.StringSemitoneOffsets != null && p.Tuning.StringSemitoneOffsets.SequenceEqual(activeOffsets);
                                }
                                else
                                {
                                    match = true;
                                }
                                if (match)
                                {
                                    list.Add((entry, p.InstrumentName));
                                    break;
                                }
                            }
                        }
                        cachedSameTuningSongs = list;
                    }
                    catch
                    {
                    }
                });

                UpdateTuningShift();

                // Where the previous one was, before the audio thread gets it
                if (previous != null)
                {
                    songPlayer.SeekTime(previous.CurrentSecond);
                    songPlayer.Paused = previous.Paused;
                }

                if (ChartPlayerGame.Instance.Scene3D != null)
                {
                    ChartPlayerGame.Instance.Scene3D.Stop();
                    ChartPlayerGame.Instance.Scene3D.Dispose();
                    ChartPlayerGame.Instance.Scene3D = null;
                }

                //songPlayer.SeekTime(Math.Max(songPlayer.SongInstrumentNotes.Notes[0].TimeOffset - 2, 0));

                ChartPlayerGame.Instance.Plugin.SetSongPlayer(songPlayer);

                sectionInterface.SetSongPlayer(songPlayer);

                vocalText.SongPlayer = songPlayer;
                SongPlayerSettings settings = ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings;

                if (part.InstrumentType == ESongInstrumentType.Drums)
                {
                    ChartPlayerGame.Instance.Scene3D = new DrumPlayerScene3D(songPlayer);
                    tunerButton.Visible = false;
                }
                else if (part.InstrumentType == ESongInstrumentType.Keys)
                {
                    ChartPlayerGame.Instance.Scene3D = new KeysPlayerScene3D(songPlayer);
                    tunerButton.Visible = false;
                }
                else
                {
                    FretPlayerScene3D fretScene = new FretPlayerScene3D(songPlayer)
                    {
                        DetectSemitoneOffset = (settings.BassUsingGuitar && (part.InstrumentType == ESongInstrumentType.BassGuitar)) ? 12 : 0,
                        DisplayNotes = !hideNotesButton.IsPressed,
                        CapoFret = part.CapoFret
                    };

                    ChartPlayerGame.Instance.Scene3D = fretScene;
                    tunerButton.Visible = true;
                }

                settings.ApplyToScene(ChartPlayerGame.Instance.Scene3D as ChartScene3D);

                if (previous != null)
                {
                    (ChartPlayerGame.Instance.Scene3D as ChartScene3D)?.ResetScore(previous.CurrentSecond);
                }
                else
                {
                    // A new song: the last one's repeat section doesn't apply (a reload keeps it)
                    ClearLoopMarkers();

                    SongStatsEntry stats = songIndex.GetSongStats(song, songList.CurrentInstrument);

                    stats.LastPlayed = DateTime.Now;
                    stats.NumPlays++;

                    songIndex.SaveStats(songList.CurrentInstrument);
                }

                // A new song plays, also when the last one was paused
                pauseButton.SetPressed(songPlayer.Paused);

                songNameText.Text = song.SongName;
                songArtistText.Text = song.ArtistName;
                songInstrumentText.Text = songPlayer.SongInstrumentPart.ToString();

                float lastBeatTime = 0;

                Dictionary<int, int> beatHistogram = new();

                foreach (SongBeat beat in songPlayer.SongStructure.Beats)
                {
                    if (lastBeatTime > 0)
                    {
                        float delta = beat.TimeOffset - lastBeatTime;

                        int currentCount = 0;

                        int bpm = (int)Math.Round((1.0 / delta) * 60);

                        beatHistogram.TryGetValue(bpm, out currentCount);

                        beatHistogram[bpm] = currentCount + 1;
                    }

                    lastBeatTime = beat.TimeOffset;
                }

                songBPM = beatHistogram.OrderByDescending(b => b.Value).FirstOrDefault().Key;

                bpmText.StringBuilder.Clear();
                bpmText.StringBuilder.Append("BPM: ");
                bpmText.StringBuilder.AppendNumber(songBPM);

                // Whole seconds, as the play time: rounding them would make 3:59.6 "3:60"
                int songLengthSeconds = (int)songPlayer.SongLengthSeconds;

                songLengthText.Text = (songLengthSeconds / 60).ToString() + ":" + (songLengthSeconds % 60).ToString("00");

                UpdateContentLayout();

                GC.Collect();
            }
            catch (Exception ex)
            {
                Layout.Current.ShowContinuePopup("Failed to create song player: " + ex.ToString(), null);
            }
        }

        public void ClearLoopMarkers()
        {
            CancelLoopRecap();
            lastLoopPassAccuracy = null;
            (ChartPlayerGame.Instance.Scene3D as ChartScene3D)?.ClearLoopCueHistory();
            LoopMarkerStartSecond = -1;
            LoopMarkerEndSecond = -1;
        }

        public void SetLoopMarkerHover(bool isHovering)
        {
            bool shouldShowCursor = !isHovering &&
                (songPlayer == null || songPlayer.Paused || mouseIdleFrames <= 200);
            ChartPlayerGame.Instance.Plugin.IsMouseVisible = shouldShowCursor;
        }

        public float GetLoopLeadInStart()
        {
            float leadIn = ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.LoopLeadInSeconds;
            return Math.Max(0.0f, LoopMarkerStartSecond - leadIn);
        }

#if WINDOWS
        [DllImport("kernel32.dll")]
        public static extern uint SetThreadExecutionState(uint esFlags);
        public const uint ES_CONTINUOUS = 0x80000000;
        public const uint ES_SYSTEM_REQUIRED = 0x00000001;
        public const uint ES_DISPLAY_REQUIRED = 0x00000002;
#endif

        Vector2 lastMousePosition;
        int mouseIdleFrames = 0;

        public override void HandleInput(InputManager inputManager)
        {
            base.HandleInput(inputManager);

            if (endMenuShown)
            {
                if (inputManager.WasPressed("PauseGame"))
                {
                    if (queuedNextSong != null)
                        PlayQueuedNextSong();
                    else
                        ReplaySong();
                }
                if (inputManager.WasPressed("HoldLoopRecap"))
                {
                    ToggleEndSongHold();
                }
                if (inputManager.WasClicked("Exit", this))
                {
                    QuitSong();
                }
                return;
            }

            if (inputManager.WasPressed("PauseGame"))
            {
                TogglePaused();
            }

            if (inputManager.WasPressed("HoldLoopRecap"))
            {
                ToggleRecapHold();
            }

            if (inputManager.WasClicked("Exit", this))
            {
                if (loopState == ELoopState.LoopRecap)
                {
                    ExitLoopFromRecap();
                    return;
                }
                ShowExitMenu();
            }

            Vector2 mousePosition = inputManager.MousePosition;

            if (Vector2.Distance(mousePosition, lastMousePosition) > 10)
            {
                mouseIdleFrames = 0;

                ChartPlayerGame.Instance.Plugin.IsMouseVisible = true;

                lastMousePosition = mousePosition;
            }
            else if (Layout.Current.ActiveUIElement != this)
            {
                // A popup is open (the song list, which doesn't pause the song, shows the pointer): it keeps the
                // pointer, and the idle time starts again when it closes
                mouseIdleFrames = 0;
            }
            else
            {
                if ((songPlayer != null) && (!songPlayer.Paused))
                {
                    mouseIdleFrames++;

                    if (mouseIdleFrames > 200)
                        ChartPlayerGame.Instance.Plugin.IsMouseVisible = false;
                }
            }

            // Keep the monitor from turning off
#if WINDOWS
            SetThreadExecutionState(ES_DISPLAY_REQUIRED | ES_SYSTEM_REQUIRED);
#endif

            //vocalText.FontScale = (float)PixGame.Instance.ScreenHeight / 800f;
            if (inputManager.WasPressed("LoopMarkerStart") && (songPlayer != null))
            {
                ToggleLoopStart(songPlayer.CurrentSecond);               
            }
            if (inputManager.WasPressed("LoopMarkerEnd") && (songPlayer != null))
            {
                ToggleLoopEnd(songPlayer.CurrentSecond);
            }
        }

        public void ToggleLoopStart(float second)
        {
            CancelLoopRecap();
            lastLoopPassAccuracy = null;
            (ChartPlayerGame.Instance.Scene3D as ChartScene3D)?.ClearLoopCueHistory();
            if (LoopMarkerStartSecond == -1)
            {
                if ((LoopMarkerEndSecond == -1) || (LoopMarkerEndSecond > second))
                {
                    LoopMarkerStartSecond = second;
                }
            }
            else
            {
                LoopMarkerStartSecond = -1;
            }
        }

        public void ToggleLoopEnd(float second)
        {
            CancelLoopRecap();
            lastLoopPassAccuracy = null;
            (ChartPlayerGame.Instance.Scene3D as ChartScene3D)?.ClearLoopCueHistory();
            if (LoopMarkerEndSecond == -1)
            {
                if ((LoopMarkerStartSecond == -1) || (LoopMarkerStartSecond < second))
                {
                    LoopMarkerEndSecond = second;
                }
            }
            else
            {
                LoopMarkerEndSecond = -1;
            }
        }

        bool didPause = false;
        float startDragSecs = 0;

        public override bool HandleTouch(in Touch touch)
        {
            if (!base.HandleTouch(touch))
            {
                if (songPlayer != null)
                {
                    if (IsTap(touch, this) && !didPause)
                    {
                        TogglePaused();
                    }

                    switch (touch.TouchState)
                    {
                        case ETouchState.Pressed:
                            CaptureTouch(touch);

                            startDragSecs = songPlayer.CurrentSecond;

                            if (!songPlayer.Paused)
                            {
                                TogglePaused();

                                didPause = true;
                            }
                            break;
                        case ETouchState.Moved:
                            CancelLoopRecap();
                            float delta = (touch.Position.X - TouchCaptureStartPosition.X) + (touch.Position.Y - TouchCaptureStartPosition.Y);

                            songPlayer.SeekTime(startDragSecs + (delta / 100));

                            break;
                        case ETouchState.Released:
                        case ETouchState.Invalid:
                            didPause = false;
                            ReleaseTouch();
                            break;
                        default:
                            break;
                    }
                }
            }

            return true;
        }

        public void Pause()
        {
            if (songPlayer != null)
            {
                if (!songPlayer.Paused)
                    TogglePaused();
            }
        }

        /// <summary>Whether a song is loaded and not paused.</summary>
        public bool IsPlaying
        {
            get { return (songPlayer != null) && !songPlayer.Paused; }
        }

        public void Resume()
        {
            if ((songPlayer != null) && songPlayer.Paused)
                TogglePaused();
        }

        /// <summary>Adds a tag to the current song, for the instrument it's played on, or removes it.</summary>
        public void SetTag(string tag, bool isSet)
        {
            if (currentSong == null)
                return;

            SongStatsEntry stats = songIndex.GetSongStats(currentSong, currentInstrumentType);

            if (isSet)
                stats.AddTag(tag);
            else
                stats.RemoveTag(tag);

            songIndex.SaveStats(currentInstrumentType);

            songList.UpdateTags();
        }

        /// <summary>Plays the song from the beginning.</summary>
        public void Restart()
        {
            if (songPlayer == null)
                return;

            SeekTime(0);

            Resume();
        }

        public void TogglePaused()
        {
            if (endMenuShown)
            {
                if (queuedNextSong != null)
                    PlayQueuedNextSong();
                else
                    ReplaySong();
                return;
            }
            if (loopState == ELoopState.LoopRecap)
            {
                EnterLoopPreRoll();
                return;
            }
            if (songPlayer != null)
            {
                if (songPlayer.Paused && LoopMarkerStartSecond >= 0 && LoopMarkerEndSecond > LoopMarkerStartSecond)
                {
                    SeekTime(GetLoopLeadInStart());
                }

                songPlayer.Paused = !songPlayer.Paused;
            }

            pauseButton.SetPressed(songPlayer.Paused);
        }

        // The exit menu, shown when Escape is pressed in the song: restart the song from the start, or quit it,
        // coming back to the song list
        void ShowExitMenu()
        {
            Pause();

            List<MenuItem> items = new List<MenuItem>();

            items.Add(new ContextMenuItem()
            {
                Text = "Restart",
                SelectAction = ReplaySong
            });

            items.Add(new ContextMenuItem()
            {
                Text = "Options",
                SelectAction = delegate
                {
                    ChartPlayerGame.Instance.Plugin.IsMouseVisible = true;
                    Layout.Current.ShowPopup(settingsInterface);
                }
            });

            items.Add(new ContextMenuItem()
            {
                Text = "Help",
                SelectAction = delegate
                {
                    ChartPlayerGame.Instance.Plugin.IsMouseVisible = true;

                    Layout.Current.ShowPopup(new HelpDialog(
                        new HelpSection("Playback")
                            .Add("Space, click", "Pause / resume")
                            .Add("Drag", "Scrub")
                            .Add("Left / Right", "Step back / forward")
                            .Add("Wheel", "Step back / forward")
                            .Add("Esc", "Song list"),
                        new HelpSection("Song outline (top)")
                            .Add("Click", "Go to a section")
                            .Add("Shift+click", "Go to that point")
                            .Add("Double-click", "Set loop start / end at cursor"),
                        new HelpSection("Looping")
                            .Add("[", "Loop start (set / clear)")
                            .Add("]", "Loop end (set / clear)"),
                        new HelpSection("Bottom bar")
                            .Add("Speed", "Slow down (same pitch)")
                            .Add("- 0 +", "Transpose (semitones)")
                            .Add("Notes", "Hide notes (guitar, bass)")
                            .Add("Tuner", "Tuner (guitar, bass)")
                            .Add("Score", "Notes hit / played")
                            .Add("Options", "Song folder, display, audio"),
                        new HelpSection("Window")
                            .Add("F11, Alt+Enter", "Fullscreen"),
                        new HelpSection("Voice (say \"check one two\" first)")
                            .Add("Play ...", "A title, an artist, or \"title by artist\"")
                            .Add("Pause / continue", "Pause / resume")
                            .Add("Restart", "Play from the beginning")
                            .Add("Loop start / end", "Set / clear")
                            .Add("Add / remove tag ...", "Tag this song (\"favorite\" too)")
                            .Add("Show tag ...", "Song list, only that tag")
                            .Add("Show songs", "Song list")));
                }
            });

            if (tunerButton != null && tunerButton.Visible)
            {
                items.Add(new ContextMenuItem()
                {
                    Text = "Tuner",
                    SelectAction = delegate
                    {
                        tunerWrapper.Visible = !tunerWrapper.Visible;
                        UpdateContentLayout();
                    }
                });
            }

            items.Add(new ContextMenuItem()
            {
                Text = "Quit",
                SelectAction = QuitSong
            });

            Menu menu = new Menu(items);

            Layout.Current.ShowPopup(menu, ContentBounds.Center);
        }

        // The end menu, shown when the song reaches its end: its score is the final accuracy, and replay restarts
        // the song from the start, quit returns to the song list
        void ShowEndSongMenu()
        {
            ChartScene3D chartScene = (ChartPlayerGame.Instance.Scene3D as ChartScene3D);

            int totalNotes = (chartScene != null) ? chartScene.NumNotesTotal : 0;
            int detectedNotes = (chartScene != null) ? chartScene.NumNotesDetected : 0;

            // Persist the best (highest accuracy) score for this song/instrument.
            if ((currentSong != null) && (totalNotes > 0))
            {
                try
                {
                    SongStatsEntry stats = songIndex.GetSongStats(currentSong, currentInstrumentType);

                    float currentPercent = (float)detectedNotes / (float)totalNotes;
                    float bestPercent = (stats.BestTotalNotes > 0)
                        ? ((float)stats.BestDetectedNotes / (float)stats.BestTotalNotes)
                        : -1.0f;

                    if (currentPercent > bestPercent)
                    {
                        stats.BestDetectedNotes = detectedNotes;
                        stats.BestTotalNotes = totalNotes;
                        songIndex.SaveStats(currentInstrumentType);
                    }
                }
                catch (Exception ex)
                {
                    Logger.Log("Couldn't save best score: " + ex.Message);
                }
            }

            float percent = (totalNotes > 0) ? (detectedNotes * 100f / totalNotes) : 0f;
            endSongScoreText.Text = (totalNotes == 0) ? "0 / 0 (0.0%)" : $"{detectedNotes} / {totalNotes} ({percent:0.0}%)";

            ShuffleNextSong();

            float delay = ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.LoopEndRecapSeconds;

            endMenuShown = true;

            if (delay <= 0f && queuedNextSong != null)
            {
                PlayQueuedNextSong();
                return;
            }

            endSongPaused = false;
            endSongPausedElapsedTicks = 0;
            endSongHoldButton.Text = "Hold (H)";
            endSongProgressFill.DesiredWidth = RecapBarWidth;
            endSongOverlay.Visible = true;
            ChartPlayerGame.Instance.Plugin.IsMouseVisible = true;
            UpdateContentLayout();
            endSongSkipFirstTick = true;
            endSongStartTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        }

        void HideEndSongMenu()
        {
            if (endSongOverlay != null)
                endSongOverlay.Visible = false;

            endMenuShown = false;
            endSongPaused = false;
            queuedNextSong = null;
            queuedNextPartName = null;
        }

        void PlayQueuedNextSong()
        {
            if (queuedNextSong == null)
                return;

            SongIndexEntry nextSong = queuedNextSong;
            string nextPart = queuedNextPartName;

            HideEndSongMenu();

            SetSong(nextSong, currentInstrumentType, nextPart, audioName: null);
        }

        void ToggleEndSongHold()
        {
            endSongPaused = !endSongPaused;
            if (endSongPaused)
                endSongPausedElapsedTicks = System.Diagnostics.Stopwatch.GetTimestamp() - endSongStartTimestamp;
            endSongHoldButton.Text = endSongPaused ? "Resume (H)" : "Hold (H)";
            UpdateContentLayout();
        }

        void ShuffleNextSong()
        {
            PickRandomSameTuningSong(queuedNextSong);

            if (queuedNextSong == null)
                endSongNextText.Text = "No other matching-tuning song found";
            else
                endSongNextText.Text = $"Next (same tuning): {queuedNextSong.SongName} - {queuedNextSong.ArtistName}";

            UpdateContentLayout();
        }

        void PickRandomSameTuningSong(SongIndexEntry excludeEntry)
        {
            string tuningKey = currentInstrumentType.ToString() + "|" + ((songPlayer?.SongInstrumentPart?.Tuning?.StringSemitoneOffsets != null)
                ? string.Join(",", songPlayer.SongInstrumentPart.Tuning.StringSemitoneOffsets)
                : ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.SongTuningMode.ToString());

            List<(SongIndexEntry entry, string partName)> source = null;
            if (cachedTuningKey == tuningKey && cachedSameTuningSongs != null)
            {
                source = cachedSameTuningSongs;
            }
            else
            {
                // fallback one-time scan
                source = new List<(SongIndexEntry entry, string partName)>();
                List<int> activeOffsets = songPlayer?.SongInstrumentPart?.Tuning?.StringSemitoneOffsets;
                foreach (var entry in songIndex.Songs)
                {
                    if (entry == currentSong)
                        continue;
                    string songPath = songIndex.GetSongPath(entry);
                    SongData sd = null;
                    try
                    {
                        using (Stream songStream = File.OpenRead(Path.Combine(songPath, "song.json")))
                        {
                            sd = JsonSerializer.Deserialize<SongData>(songStream, SerializationUtil.CondensedSerializerOptions);
                        }
                    }
                    catch
                    {
                        continue;
                    }
                    if (sd == null || sd.InstrumentParts == null)
                        continue;
                    foreach (var part in sd.InstrumentParts)
                    {
                        if (part.InstrumentType != currentInstrumentType)
                            continue;
                        bool match = false;
                        if (activeOffsets != null)
                        {
                            match = part.Tuning?.StringSemitoneOffsets != null && part.Tuning.StringSemitoneOffsets.SequenceEqual(activeOffsets);
                        }
                        else
                        {
                            match = true;
                        }
                        if (match)
                        {
                            source.Add((entry, part.InstrumentName));
                            break;
                        }
                    }
                }
                cachedSameTuningSongs = source;
                cachedTuningKey = tuningKey;
            }

            var candidates = new List<(SongIndexEntry entry, string partName)>();
            foreach (var c in source)
            {
                if (c.entry == currentSong)
                    continue;
                candidates.Add(c);
            }

            if (excludeEntry != null && candidates.Count >= 2)
                candidates = candidates.Where(c => c.entry != excludeEntry).ToList();

            if (candidates.Count == 0)
            {
                queuedNextSong = null;
                queuedNextPartName = null;
                return;
            }

            var pick = candidates[endSongRandom.Next(candidates.Count)];
            queuedNextSong = pick.entry;
            queuedNextPartName = pick.partName;
        }

        void ReplaySong()
        {
            if (currentSong != null)
            {
                ClearLoopMarkers();
                LoadSong(currentSong, currentInstrumentType, currentPartName, currentAudioName, previous: null);
            }

            HideEndSongMenu();
        }

        void QuitSong()
        {
            HideEndSongMenu();

            Pause();

            // Stop the song's playback and release its resources before returning to the song list
            if (songPlayer != null)
            {
                songPlayer.Paused = true;
                ChartPlayerGame.Instance.Plugin.SetSongPlayer(null);
                songPlayer = null;
            }

            currentSong = null;
            songData = null;

            if (ChartPlayerGame.Instance.Scene3D != null)
            {
                ChartPlayerGame.Instance.Scene3D.Stop();
                ChartPlayerGame.Instance.Scene3D.Dispose();
                ChartPlayerGame.Instance.Scene3D = null;
            }

            ShowSongs();
        }

        void ApplySettings(SongPlayerSettings settings)
        {
            // Muted stems and the tuning offset take effect when a song loads: reloaded only if they change for this song
            // (E Standard to None changes nothing for a song in E Standard at A440)
            if ((songPlayer != null) &&
                ((songPlayer.MutePartStems != settings.MutePartStems) ||
                 (songPlayer.GetTuningOffsetSemitones(settings.SongTuningMode) != songPlayer.TuningOffsetSemitones)))
            {
                ReloadSong();
            }
            else
            {
                if (songPlayer != null)
                {
                    songPlayer.SongTuningMode = settings.SongTuningMode;
                    songPlayer.ShiftGuitar = settings.TuningShiftByMidi;
                }

                // Loading a song sends it otherwise
                UpdateTuningShift();
            }

            settings.ApplyToScene(ChartPlayerGame.Instance.Scene3D as ChartScene3D);

            // Check if song path changed
            if (settings.SongPath != songBasePath)
            {
                songBasePath = settings.SongPath;

                songIndex = new SongIndex(songBasePath, forceRescan: false);

                songList.SetSongIndex(songIndex);
            }

            ChartPlayerGame.Instance.Scale = settings.InterfaceSize;
            Layout.Current.UpdateLayout();
        }

        public void SeekTime(float secs)
        {
            seekSecs = secs;
            needSeek = true;
        }

        void DoSeekTime(float secs)
        {
            songPlayer.SeekTime(secs);

            ChartScene3D fretScene = (ChartPlayerGame.Instance.Scene3D as ChartScene3D);

            if (fretScene != null)
            {
                fretScene.ResetScore(secs);
            }
        }

        public void CheckLoopMarkers()
        {
            ChartScene3D chartScene = (ChartPlayerGame.Instance.Scene3D as ChartScene3D);

            if (LoopMarkerStartSecond < 0 || LoopMarkerEndSecond <= LoopMarkerStartSecond)
            {
                loopState = ELoopState.Inactive;
                HideRecapOverlay();
                if (chartScene != null)
                {
                    chartScene.LoopScoringEnabled = true;
                    chartScene.ActiveLoopStartSecond = -1f;
                    chartScene.ActiveLoopEndSecond = -1f;
                }
                return;
            }

            if (chartScene != null)
            {
                chartScene.ActiveLoopStartSecond = LoopMarkerStartSecond;
                chartScene.ActiveLoopEndSecond = LoopMarkerEndSecond;
            }

            if (loopState == ELoopState.Inactive)
            {
                loopState = (songPlayer.CurrentSecond < LoopMarkerStartSecond) ? ELoopState.LoopPreRoll : ELoopState.PlayingLoop;
            }

            if (loopState == ELoopState.PlayingLoop && !songPlayer.Paused && songPlayer.CurrentSecond >= LoopMarkerEndSecond)
            {
                songPlayer.Paused = true;
                pauseButton.SetPressed(true);

                activeRecapSnapshot = chartScene?.CaptureLoopPassSnapshot(LoopMarkerStartSecond, LoopMarkerEndSecond, lastLoopPassAccuracy);
                if (activeRecapSnapshot != null)
                    lastLoopPassAccuracy = activeRecapSnapshot.AccuracyPercent;

                var settings = ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings;
                if (settings.LoopEndRecapSeconds <= 0f)
                {
                    EnterLoopPreRoll();
                }
                else
                {
                    loopState = ELoopState.LoopRecap;
                    recapPaused = false;
                    recapPausedElapsedTicks = 0;
                    recapStartTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
                    ShowRecapOverlay();
                }
            }
            else if (loopState == ELoopState.LoopRecap)
            {
                var settings = ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings;
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                long elapsedTicks = now - recapStartTimestamp;
                if (recapPaused)
                {
                    // freeze: adjust start timestamp so elapsed stays constant
                    recapStartTimestamp = now - recapPausedElapsedTicks;
                    elapsedTicks = recapPausedElapsedTicks;
                }
                else
                {
                    recapPausedElapsedTicks = elapsedTicks;
                }

                float elapsed = (float)elapsedTicks / System.Diagnostics.Stopwatch.Frequency;
                UpdateRecapOverlayProgress(1f - (elapsed / Math.Max(settings.LoopEndRecapSeconds, 0.001f)));

                if (elapsed >= settings.LoopEndRecapSeconds)
                {
                    HideRecapOverlay();
                    EnterLoopPreRoll();
                }
            }
            else if (loopState == ELoopState.LoopPreRoll)
            {
                if (songPlayer.CurrentSecond >= LoopMarkerStartSecond)
                {
                    loopState = ELoopState.PlayingLoop;
                    if (chartScene != null) chartScene.LoopScoringEnabled = true;
                }
            }
        }

        public void EnterLoopPreRoll()
        {
            HideRecapOverlay();
            loopState = ELoopState.LoopPreRoll;
            ChartScene3D chartScene = (ChartPlayerGame.Instance.Scene3D as ChartScene3D);
            var settings = ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings;
            if (chartScene != null)
                chartScene.LoopScoringEnabled = (LoopMarkerStartSecond <= GetLoopLeadInStart());
            SeekTime(GetLoopLeadInStart());
            if (songPlayer.Paused)
            {
                songPlayer.Paused = false;
                pauseButton.SetPressed(false);
            }
        }

        public void CancelLoopRecap()
        {
            if (loopState == ELoopState.LoopRecap)
            {
                HideRecapOverlay();
                loopState = ELoopState.Inactive;
            }
        }

        void ShowRecapOverlay()
        {
            if (recapOverlay == null || activeRecapSnapshot == null)
                return;

            recapScoreText.Text = $"{activeRecapSnapshot.DetectedNotes} / {activeRecapSnapshot.TotalNotes} ({activeRecapSnapshot.AccuracyPercent:0.0}%)";

            if (activeRecapSnapshot.PreviousAccuracyPercent is float prev)
            {
                float delta = activeRecapSnapshot.AccuracyPercent - prev;
                recapDeltaText.Text = $"{(delta >= 0f ? "+" : "")}{delta:0.0}%";
                recapDeltaText.TextColor = delta >= 0f ? new UIColor(0.2f, 0.9f, 0.3f) : UIColor.Orange;
                recapDeltaText.Visible = true;
            }
            else
            {
                recapDeltaText.Visible = false;
            }

            recapBreakdownText.Text = $"Unplayed: {activeRecapSnapshot.UnplayedCount}   Wrong Pitch: {activeRecapSnapshot.WrongPitchCount}   Late: {activeRecapSnapshot.LateCount}";


            recapHoldButton.Text = "Hold (H)";
            UpdateRecapOverlayProgress(1f);
            recapOverlay.Visible = true;
            ChartPlayerGame.Instance.Plugin.IsMouseVisible = true;
            UpdateContentLayout();
        }

        void HideRecapOverlay()
        {
            if (recapOverlay != null)
                recapOverlay.Visible = false;
        }

        void UpdateRecapOverlayProgress(float progress)
        {
            if (recapProgressFill != null)
                recapProgressFill.DesiredWidth = RecapBarWidth * Math.Clamp(progress, 0f, 1f);
            recapOverlay?.UpdateContentLayout();
        }

        void ToggleRecapHold()
        {
            if (loopState != ELoopState.LoopRecap)
                return;
            recapPaused = !recapPaused;
            if (recapPaused)
                recapPausedElapsedTicks = System.Diagnostics.Stopwatch.GetTimestamp() - recapStartTimestamp;
            recapHoldButton.Text = recapPaused ? "Resume (H)" : "Hold (H)";
            UpdateContentLayout();
        }

        void ExitLoopFromRecap()
        {
            ClearLoopMarkers();
            if (songPlayer != null && songPlayer.Paused)
            {
                songPlayer.Paused = false;
                pauseButton.SetPressed(false);
            }
        }

        
        List<int> lastStringOffsets;
        float lastA440CentsOffset = float.NaN;
        float lastSemitoneOffset = float.NaN;
        bool lastIsBass;

        public void SyncTunerWithSongPlayer(SongPlayer songPlayer)
        {
            SongInstrumentPart part = songPlayer?.SongInstrumentPart;
            SongData song = songPlayer?.Song;

            if ((part == null) ||
                (song == null) ||
                (part.InstrumentType == ESongInstrumentType.Drums) ||
                (part.InstrumentType == ESongInstrumentType.Keys) ||
                (part.InstrumentType == ESongInstrumentType.Vocals))
            {
                if (!float.IsNaN(lastA440CentsOffset))
                {
                    tunerInterface.ClearSongTuning();
                    lastStringOffsets = null;
                    lastA440CentsOffset = float.NaN;
                    lastSemitoneOffset = float.NaN;
                }
                return;
            }

            List<int> offsets = part.Tuning?.StringSemitoneOffsets;
            bool isBass = ((offsets != null) && (offsets.Count == 4)) ||
                part.InstrumentType.ToString().Contains("Bass", StringComparison.OrdinalIgnoreCase);

            float a440Cents;
            float semitoneOffset;

            if (songPlayer.SongTuningMode == ESongTuningMode.None)
            {
                a440Cents = (float)song.A440CentsOffset;
                semitoneOffset = 0;
            }
            else
            {
                a440Cents = 0;
                semitoneOffset = (float)(
                    songPlayer.PitchShiftSemitones -
                    songPlayer.TuningOffsetSemitones +
                    (song.A440CentsOffset / 100.0));
            }

            bool changed =
                !ReferenceEquals(offsets, lastStringOffsets) ||
                (a440Cents != lastA440CentsOffset) ||
                (semitoneOffset != lastSemitoneOffset) ||
                (isBass != lastIsBass);

            if (changed)
            {
                tunerInterface.SetSongTuning(offsets, a440Cents, semitoneOffset, isBass);
                lastStringOffsets = offsets;
                lastA440CentsOffset = a440Cents;
                lastSemitoneOffset = semitoneOffset;
                lastIsBass = isBass;
            }
        }
        int lastLoadedLoudness = 0;

        protected override void DrawContents()
        {
            if (ChartPlayerGame.Instance.Plugin.SongReloadNeeded)
            {
                ChartPlayerGame.Instance.Plugin.SongReloadNeeded = false;

                ReloadSong();
            }

            if (songPlayer != null)
            {
                if (lastLoadedLoudness != songPlayer.LoadedLoudness)
                {
                    waveFormRenderer.RenderImage(songPlayer.Loudness, songPlayer.LoadedLoudness, (songPlayer.SongRMS > 0) ? songPlayer.SongRMS : 0.25f);

                    lastLoadedLoudness = songPlayer.LoadedLoudness;
                }

                if (needSeek)
                {
                    DoSeekTime(seekSecs);

                    needSeek = false;
                }

                if (songPlayer.FinishedPlaying)
                {
                    if (!songPlayer.Paused)
                    {
                        TogglePaused();

                        songPlayer.SeekTime(0);
                    }

                    if (!endMenuShown)
                    {
                        ShowEndSongMenu();
                    }
                }

                float newSecondFloat = songPlayer.CurrentSecond;

                int newMinute = (int)(newSecondFloat / 60);
                int newSecond = (int)newSecondFloat % 60;

                if ((newMinute != currentMinute) || (newSecond != currentSecond))
                {
                    currentMinute = newMinute;
                    currentSecond = newSecond;

                    playTimeText.StringBuilder.Clear();
                    playTimeText.StringBuilder.AppendNumber(currentMinute);
                    playTimeText.StringBuilder.Append(':');
                    playTimeText.StringBuilder.AppendNumber(currentSecond, 2);

                    // Centered, and digits differ in width
                    playTimeTextWrapper.UpdateContentLayout();
                }

                // Not while the user drags it (the drag seeks)
                if (!playTimeSlider.IsEditing)
                    playTimeSlider.Value = newSecondFloat / songPlayer.SongLengthSeconds;

                CheckLoopMarkers();
            }

            FretPlayerScene3D fretScene = (ChartPlayerGame.Instance.Scene3D as FretPlayerScene3D);

            if ((fretScene != null) && tunerInterface.Visible)
            {
                SyncTunerWithSongPlayer(songPlayer);
                inputLevelDisplay.SetValue(ChartPlayerGame.Instance.Plugin.CurrentInputLevel);
                tunerInterface.UpdateTuner(fretScene.NoteDetector.CurrentPitch);
            }

            ChartScene3D chartScene = (ChartPlayerGame.Instance.Scene3D as ChartScene3D);

            if (chartScene != null)
            {
                bool useLoopWindow = chartScene.HasActiveLoopWindow;
                int totalNotes = useLoopWindow ? chartScene.LoopPassNotesTotal : chartScene.NumNotesTotal;
                int detectedNotes = useLoopWindow ? chartScene.LoopPassNotesDetected : chartScene.NumNotesDetected;

                if (useLoopWindow != lastScoreWasLoopWindow || totalNotes != lastTotalNotes || detectedNotes != lastDetectedNotes)
                {
                    lastScoreWasLoopWindow = useLoopWindow;
                    lastTotalNotes = totalNotes;
                    lastDetectedNotes = detectedNotes;

                    scoreText.StringBuilder.Clear();
                    scoreText.StringBuilder.AppendNumber(detectedNotes);
                    scoreText.StringBuilder.Append("/");
                    scoreText.StringBuilder.AppendNumber(totalNotes);

                    if (totalNotes > 0)
                    {
                        scoreText.StringBuilder.Append(" (");

                        float percent = (float)detectedNotes / (float)totalNotes;

                        if (percent == 1)
                        {
                            scoreText.StringBuilder.Append("100%)");
                        }
                        else
                        {
                            int evenPercent = (int)(percent * 100);

                            scoreText.StringBuilder.AppendNumber(evenPercent);
                            scoreText.StringBuilder.Append('.');

                            percent -= evenPercent / 100.0f;

                            scoreText.StringBuilder.AppendNumber((int)(percent * 1000));
                            scoreText.StringBuilder.Append("%)");
                        }
                    }

                    scoreTextWrapper.UpdateContentLayout();
                }

                float bpm = chartScene.CurrentBPM * songPlayer.PlaybackSpeed;

                bpm = ((int)(bpm * 10)) / 10.0f;

                if (bpm != lastBPM)
                {
                    bpmText.StringBuilder.Clear();
                    bpmText.StringBuilder.Append("BPM: ");
                    bpmText.StringBuilder.AppendNumber((int)(Math.Round(songBPM * songPlayer.PlaybackSpeed)));
                    bpmText.StringBuilder.Append(" (");
                    bpmText.StringBuilder.AppendNumber((int)bpm);
                    bpmText.StringBuilder.Append('.');
                    bpmText.StringBuilder.AppendNumber((int)((bpm - Math.Floor(bpm)) * 10));
                    bpmText.StringBuilder.Append(')');

                    lastBPM = bpm;

                    bpmInterface.UpdateContentLayout();
                }
            }                      

            if (endMenuShown)
            {
                float delay = ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.LoopEndRecapSeconds;
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                if (endSongSkipFirstTick)
                {
                    endSongSkipFirstTick = false;
                    endSongStartTimestamp = now;
                    endSongPausedElapsedTicks = 0;
                    endSongProgressFill.DesiredWidth = RecapBarWidth;
                    endSongOverlay?.UpdateContentLayout();
                    return;
                }
                long elapsedTicks;
                if (endSongPaused)
                {
                    endSongStartTimestamp = now - endSongPausedElapsedTicks;
                    elapsedTicks = endSongPausedElapsedTicks;
                }
                else
                {
                    long prevElapsed = endSongPausedElapsedTicks;
                    long rawElapsed = now - endSongStartTimestamp;
                    long delta = rawElapsed - prevElapsed;
                    long maxDelta = (long)(0.1 * System.Diagnostics.Stopwatch.Frequency);
                    if (delta > maxDelta)
                        delta = maxDelta;
                    if (delta < 0)
                        delta = 0;
                    long newElapsed = prevElapsed + delta;
                    long delayTicks = (long)(delay * System.Diagnostics.Stopwatch.Frequency);
                    if (newElapsed > delayTicks)
                        newElapsed = delayTicks;
                    endSongPausedElapsedTicks = newElapsed;
                    endSongStartTimestamp = now - newElapsed;
                    elapsedTicks = newElapsed;
                }

                float elapsed = (float)elapsedTicks / System.Diagnostics.Stopwatch.Frequency;
                if (endSongProgressFill != null)
                    endSongProgressFill.DesiredWidth = RecapBarWidth * Math.Clamp(1f - (elapsed / Math.Max(delay, 0.001f)), 0f, 1f);
                endSongOverlay?.UpdateContentLayout();

                if (elapsed >= delay)
                {
                    if (queuedNextSong != null)
                    {
                        PlayQueuedNextSong();
                    }
                    else
                    {
                        endSongStartTimestamp = now - (long)(delay * System.Diagnostics.Stopwatch.Frequency);
                        endSongPaused = true;
                        endSongPausedElapsedTicks = (long)(delay * System.Diagnostics.Stopwatch.Frequency);
                        if (endSongHoldButton != null)
                            endSongHoldButton.Text = "Resume (H)";
                    }
                }
            }

            base.DrawContents();
        }
    }

    public class SongSectionInterface : Dock
    {
        SongPlayer songPlayer;
        List<float> sectionDensity = new List<float>();
        float maxDensity;
        float endTime;
        List<SongSection> sections;
        bool isDraggingTime;
        float dragStartTime;
        bool draggedTimeRange;
        int draggedLoopMarker;

        public SongSectionInterface()
        {
        }

        public void SetSongPlayer(SongPlayer songPlayer)
        {
            this.songPlayer = songPlayer;

            sectionDensity.Clear();

            sections = songPlayer.SongInstrumentNotes.Sections;

            int minUsefulSections = 3;

            if (sections.Count < minUsefulSections)
            {
                sections = songPlayer.SongStructure.Sections;
            }

            if (sections.Count < minUsefulSections)
            {
                sections = new();
                endTime = songPlayer.SongLengthSeconds;

                return;
            }

            foreach (SongSection section in sections)
            {
                int density = 0;

                switch (songPlayer.SongInstrumentPart.InstrumentType)
                {
                    case ESongInstrumentType.LeadGuitar:
                    case ESongInstrumentType.RhythmGuitar:
                    case ESongInstrumentType.BassGuitar:
                        density = GetDensity(section, songPlayer.SongInstrumentNotes.Notes);
                        break;
                    case ESongInstrumentType.Keys:
                        density = GetDensity(section, songPlayer.SongKeyboardNotes.Notes);
                        break;
                    case ESongInstrumentType.Drums:
                        density = GetDensity(section, songPlayer.SongDrumNotes.Notes);
                        break;
                    case ESongInstrumentType.Vocals:
                        break;
                }

                sectionDensity.Add((float)density / (section.EndTime - section.StartTime));
            }

            maxDensity = sectionDensity.Max();

            endTime = sections.Last().EndTime;
        }

        int GetDensity<T>(SongSection section, IEnumerable<T> notes) where T : struct, ISongEvent
        {
            T? lastNote = null;

            int density = 0;

            var blah = notes.Where(n => ((n.TimeOffset >= section.StartTime) && (n.TimeOffset < section.EndTime))).ToList();

            foreach (var note in notes.Where(n => ((n.TimeOffset >= section.StartTime) && (n.TimeOffset < section.EndTime))))
            {
                if ((note is SongNote songNote) && (lastNote is SongNote lastSongNote))
                {
                    if (songNote.Techniques.HasFlag(ESongNoteTechnique.Chord))
                    {
                        density += (songNote.ChordID != lastSongNote.ChordID) ? 5 : 1;
                    }
                    else
                    {
                        density += (songNote.Fret != lastSongNote.Fret) ? 5 : 1;
                    }
                }
                else if ((note is SongDrumNote drumNote) && (lastNote is SongDrumNote lastDrumNote))
                {
                    density += ((drumNote.KitPiece != lastDrumNote.KitPiece) || (drumNote.Articulation != lastDrumNote.Articulation)) ? 5 : 1;
                }
                else if ((note is SongKeyboardNote keyNote) && (lastNote is SongKeyboardNote lastKeyNote))
                {
                    density += (keyNote.Note == lastKeyNote.Note) ? 5 : 1;
                }

                lastNote = note;
            }

            return density;
        }

        protected override void GetContentSize(out float width, out float height)
        {
            width = Layout.Current.Bounds.Width * .9f;
            height = Layout.Current.Bounds.Height * .1f;
        }

public override bool HandleTouch(in Touch touch)
        {
            if (songPlayer == null)
                return false;

            float time = Math.Clamp(endTime * ((touch.Position.X - ContentBounds.X) / ContentBounds.Width), 0.0f, endTime);

            if (IsDoubleTap(touch, this))
            {
                SongPlayerInterface playerUi = SongPlayerInterface.Instance;

                if (playerUi.LoopMarkerStartSecond == -1)
                {
                    playerUi.LoopMarkerStartSecond = time;
                    playerUi.LoopMarkerEndSecond = -1;
                }
                else if (playerUi.LoopMarkerEndSecond == -1)
                {
                    if (Math.Abs(time - playerUi.LoopMarkerStartSecond) < 0.25f)
                    {
                        playerUi.ClearLoopMarkers();
                    }
                    else if (time < playerUi.LoopMarkerStartSecond)
                    {
                        playerUi.LoopMarkerEndSecond = playerUi.LoopMarkerStartSecond;
                        playerUi.LoopMarkerStartSecond = time;
                        playerUi.SeekTime(playerUi.GetLoopLeadInStart());
                    }
                    else
                    {
                        playerUi.LoopMarkerEndSecond = time;
                        playerUi.SeekTime(playerUi.GetLoopLeadInStart());
                    }
                }
                else
                {
                    // Loop already defined: start a fresh selection at the cursor
                    playerUi.ClearLoopMarkers();
                    playerUi.LoopMarkerStartSecond = time;
                }

                return true;
            }
            else
            {
                if (touch.TouchState == ETouchState.Pressed)
                {
                    CaptureTouch(touch);
                    isDraggingTime = true;
                    draggedTimeRange = false;
                    draggedLoopMarker = 0;
                    dragStartTime = time;

                    SongPlayerInterface playerUi = SongPlayerInterface.Instance;
                    float startX = ContentBounds.X + (playerUi.LoopMarkerStartSecond / endTime * ContentBounds.Width);
                    float endX = ContentBounds.X + (playerUi.LoopMarkerEndSecond / endTime * ContentBounds.Width);
                    bool nearStart = playerUi.LoopMarkerStartSecond >= 0 && Math.Abs(touch.Position.X - startX) <= 10;
                    bool nearEnd = playerUi.LoopMarkerEndSecond >= 0 && Math.Abs(touch.Position.X - endX) <= 10;

                    if (nearStart || nearEnd)
                    {
                        draggedLoopMarker = nearStart && nearEnd
                            ? (Math.Abs(touch.Position.X - startX) <= Math.Abs(touch.Position.X - endX) ? 1 : 2)
                            : (nearStart ? 1 : 2);
                        return true;
                    }

                    if (Layout.Current.InputManager.IsDown("PreciseClick") || (sections.Count == 0))
                    {
                        SongPlayerInterface.Instance.SeekTime(time);
                    }
                    else
                    {
                        foreach (SongSection section in sections)
                        {
                            if ((time >= section.StartTime) && (time < section.EndTime))
                            {
                                SongPlayerInterface.Instance.SeekTime(section.StartTime);

                                break;
                            }
                        }
                    }
                }
                else if (touch.TouchState == ETouchState.Moved && isDraggingTime)
                {
                    if (draggedLoopMarker == 1)
                    {
                        SongPlayerInterface playerUi = SongPlayerInterface.Instance;
                        float maxStartTime = playerUi.LoopMarkerEndSecond >= 0
                            ? playerUi.LoopMarkerEndSecond - 0.05f
                            : endTime;
                        playerUi.LoopMarkerStartSecond = Math.Clamp(time, 0, maxStartTime);
                    }
                    else if (draggedLoopMarker == 2)
                    {
                        SongPlayerInterface playerUi = SongPlayerInterface.Instance;
                        float minEndTime = playerUi.LoopMarkerStartSecond >= 0
                            ? playerUi.LoopMarkerStartSecond + 0.05f
                            : 0;
                        playerUi.LoopMarkerEndSecond = Math.Clamp(time, minEndTime, endTime);
                    }
                    else if (Math.Abs(time - dragStartTime) > 0.1f)
                    {
                        draggedTimeRange = true;
                        SongPlayerInterface playerUi = SongPlayerInterface.Instance;
                        playerUi.LoopMarkerStartSecond = Math.Min(dragStartTime, time);
                        playerUi.LoopMarkerEndSecond = Math.Max(dragStartTime, time);
                    }
                }
                else if (touch.TouchState == ETouchState.Released || touch.TouchState == ETouchState.Invalid)
                {
                    if (isDraggingTime && draggedTimeRange)
                    {
                        SongPlayerInterface.Instance.SeekTime(SongPlayerInterface.Instance.GetLoopLeadInStart());
                    }
                    isDraggingTime = false;
                    draggedTimeRange = false;
                    draggedLoopMarker = 0;
                    ReleaseTouch();
                }

                return true;
            }
        }

        public override void HandleInput(InputManager inputManager)
        {
            base.HandleInput(inputManager);

            int wheelDelta = inputManager.MouseWheelDelta;

            if (wheelDelta != 0)
            {
                SongPlayerInterface.Instance.CancelLoopRecap();
                SongPlayerInterface.Instance.SeekTime(songPlayer.CurrentSecond + (0.2f * Math.Sign(wheelDelta)));
            }

            if (inputManager.WasClicked("FastForward", this))
            {
                SongPlayerInterface.Instance.CancelLoopRecap();
                SongPlayerInterface.Instance.SeekTime(songPlayer.CurrentSecond + 0.2f);
            }
            else if (inputManager.WasClicked("Rewind", this))
            {
                SongPlayerInterface.Instance.CancelLoopRecap();
                SongPlayerInterface.Instance.SeekTime(songPlayer.CurrentSecond - 0.2f);
            }
            
        }

        protected override void DrawContents()
        {
            base.DrawContents();

            if (songPlayer == null)
                return;

            UIColor color = UIColor.Orange;

            UIColor lineColor = UIColor.White;
            lineColor.A = 128;

            UIColor loopMarkerStartColor = UIColor.Green;
            loopMarkerStartColor.A = 128;
            UIColor loopMarkerEndColor = UIColor.Red;
            loopMarkerStartColor.A = 128;
            float currentTime = songPlayer.CurrentSecond;

            for (int i = 0; i < sections.Count; i++)
            {
                SongSection section = sections[i];

                bool isCurrent = (currentTime >= section.StartTime) && (currentTime < section.EndTime);

                if (isCurrent)
                    color.A = 235;
                else
                    color.A = 180;

                float startPercent = section.StartTime / endTime;
                float endPercent = section.EndTime / endTime;

                int startX = (int)(ContentBounds.X + (ContentBounds.Width * startPercent));

                int endX = (int)(ContentBounds.X + (ContentBounds.Width * endPercent));

                float height = ContentBounds.Height * ((float)sectionDensity[i] / (float)maxDensity);

                Layout.Current.GraphicsContext.DrawRectangle(new RectF((int)startX, (int)(ContentBounds.Bottom - (int)height), endX - startX - 2, (int)height), color);
            }

            int playPixel = (int)(((float)currentTime / endTime) * ContentBounds.Width);
            int loopMarkerStartPixel = (int)(((float)SongPlayerInterface.Instance.LoopMarkerStartSecond / endTime) * ContentBounds.Width);
            int loopMarkerEndPixel = (int)(((float)SongPlayerInterface.Instance.LoopMarkerEndSecond / endTime) * ContentBounds.Width);

            if (SongPlayerInterface.Instance.LoopMarkerStartSecond >= 0 && SongPlayerInterface.Instance.LoopMarkerEndSecond > SongPlayerInterface.Instance.LoopMarkerStartSecond)
            {
                UIColor selectionColor = UIColor.Orange;
                selectionColor.A = 48;
                Layout.Current.GraphicsContext.DrawRectangle(new RectF(ContentBounds.X + loopMarkerStartPixel, (int)ContentBounds.Top,
                    loopMarkerEndPixel - loopMarkerStartPixel, (int)ContentBounds.Height), selectionColor);
            }

            Layout.Current.GraphicsContext.DrawRectangle(new RectF(ContentBounds.X + playPixel - 1, (int)ContentBounds.Top, 2, (int)ContentBounds.Height), lineColor);

            if (SongPlayerInterface.Instance.LoopMarkerStartSecond != -1)
            {
                Layout.Current.GraphicsContext.DrawRectangle(new RectF(ContentBounds.X + loopMarkerStartPixel - 1, (int)ContentBounds.Top, 2, (int)ContentBounds.Height), loopMarkerStartColor);
            }
            if (SongPlayerInterface.Instance.LoopMarkerEndSecond != -1)
            {
                Layout.Current.GraphicsContext.DrawRectangle(new RectF(ContentBounds.X + loopMarkerEndPixel - 1, (int)ContentBounds.Top, 2, (int)ContentBounds.Height), loopMarkerEndColor);
            }          

            Vector2 mousePosition = Layout.Current.InputManager.MousePosition;
            bool overStartMarker = SongPlayerInterface.Instance.LoopMarkerStartSecond >= 0 &&
                Math.Abs(mousePosition.X - (ContentBounds.X + loopMarkerStartPixel)) <= 10 &&
                mousePosition.Y >= ContentBounds.Top && mousePosition.Y <= ContentBounds.Bottom;
            bool overEndMarker = SongPlayerInterface.Instance.LoopMarkerEndSecond >= 0 &&
                Math.Abs(mousePosition.X - (ContentBounds.X + loopMarkerEndPixel)) <= 10 &&
                mousePosition.Y >= ContentBounds.Top && mousePosition.Y <= ContentBounds.Bottom;
            bool overLoopMarker = overStartMarker || overEndMarker;
            SongPlayerInterface.Instance.SetLoopMarkerHover(overLoopMarker);

            if (overLoopMarker)
            {
                // A compact double arrow gives the native cursor a clear drag affordance over loop markers.
                int cursorX = (int)mousePosition.X + 12;
                int cursorY = (int)mousePosition.Y + 12;
                UIColor cursorColor = UIColor.White;
                Layout.Current.GraphicsContext.DrawRectangle(new RectF(cursorX - 6, cursorY - 1, 12, 3), cursorColor);
                Layout.Current.GraphicsContext.DrawRectangle(new RectF(cursorX - 8, cursorY - 3, 3, 7), cursorColor);
                Layout.Current.GraphicsContext.DrawRectangle(new RectF(cursorX + 5, cursorY - 3, 3, 7), cursorColor);
            }
        }
    }

    public class WaveFormRenderer
    {
        public UIImage Image { get; private set; }
        EditableImage editImage;
        UIColor drawColor = new UIColor(100, 100, 100);

        public WaveFormRenderer(int imageWidth, int imageHeight)
        {
            Image = new UIImage(imageWidth, imageHeight);
            editImage = new EditableImage(Image);
        }

        public void RenderImage(ReadOnlySpan<float> audioLevelData, int numPoints, float maxRMS)
        {
            editImage.Clear(UIColor.Transparent);

            int halfHeight = editImage.ImageHeight / 2;

            for (int i = 0; i < numPoints; i++)
            {
                int pixels = (int)(audioLevelData[i] * halfHeight * 0.8f / maxRMS);

                editImage.DrawLine(new System.Numerics.Vector2(i, halfHeight - pixels), new System.Numerics.Vector2(i, halfHeight + pixels), drawColor);
            }

            editImage.UpdateImageData();
        }
    }
}
