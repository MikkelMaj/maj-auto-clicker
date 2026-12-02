using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace ClickRecorder
{
    internal sealed class ClickStep
    {
        public int X { get; set; }
        public int Y { get; set; }
        public string Button { get; set; }
        public int DelayMs { get; set; }
        public int HoldMs { get; set; }
        public int? EndX { get; set; }
        public int? EndY { get; set; }
    }

    internal sealed class SequenceFile
    {
        internal const int MaxSteps = 10000;
        internal const int MaxTimeMs = 600000;
        internal const int MaxRepeats = 10000;
        internal const int MinMovementSpeed = 1;
        internal const int DefaultMovementSpeed = 50;
        internal const int MaxMovementSpeed = 200;
        private const int LegacyMovementSpeed = 100;
        private const int MaxFileBytes = 2 * 1024 * 1024;
        private const int CurrentVersion = 2;

        public int Version { get; set; }
        public List<ClickStep> Steps { get; set; }
        public int Repeats { get; set; }
        public bool Loop { get; set; }
        public int LoopWaitMs { get; set; }
        public bool LinearMovement { get; set; }
        public bool MouseSmoothing { get; set; }
        public bool PathVariation { get; set; }
        public int MovementSpeedPercent { get; set; }

        public SequenceFile()
        {
            Version = CurrentVersion;
            // Older sequence files without a speed played at 1.00.
            MovementSpeedPercent = LegacyMovementSpeed;
        }

        internal static SequenceFile Load(string path)
        {
            using (var stream = File.OpenRead(path))
            {
                if (stream.Length > MaxFileBytes)
                    throw new InvalidDataException("This sequence file is too large.");

                using (var reader = new StreamReader(stream))
                {
                    var sequence = new JavaScriptSerializer().Deserialize<SequenceFile>(reader.ReadToEnd());
                    UpgradeLegacySequence(sequence);
                    Validate(sequence);
                    return sequence;
                }
            }
        }

        internal void Save(string path)
        {
            Validate(this);
            string temporary = Path.Combine(Path.GetDirectoryName(path), Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(temporary, new JavaScriptSerializer().Serialize(this), new UTF8Encoding(false));
                if (File.Exists(path))
                    File.Replace(temporary, path, null);
                else
                    File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }

        internal static bool TryParseButton(string value, out ClickButton button)
        {
            if (value == "Left" || value == "Right" || value == "Middle")
                return Enum.TryParse(value, out button);
            button = ClickButton.Left;
            return false;
        }

        private static void UpgradeLegacySequence(SequenceFile sequence)
        {
            if (sequence == null || sequence.Version != 1 || sequence.Steps == null) return;
            sequence.LinearMovement = false;
            sequence.MouseSmoothing = false;
            sequence.PathVariation = false;
            sequence.MovementSpeedPercent = LegacyMovementSpeed;
            foreach (ClickStep step in sequence.Steps)
            {
                if (step == null) continue;
                step.EndX = null;
                step.EndY = null;
            }
            sequence.Version = CurrentVersion;
        }

        private static void Validate(SequenceFile sequence)
        {
            if (sequence == null || sequence.Version != CurrentVersion || sequence.Steps == null)
                throw new InvalidDataException("This is not a supported click sequence.");
            if (sequence.Repeats < 1 || sequence.Repeats > MaxRepeats ||
                sequence.LoopWaitMs < 0 || sequence.LoopWaitMs > MaxTimeMs ||
                sequence.Steps.Count > MaxSteps)
                throw new InvalidDataException("The repeat settings or step count are outside the allowed range.");
            if (sequence.MovementSpeedPercent < MinMovementSpeed || sequence.MovementSpeedPercent > MaxMovementSpeed)
                throw new InvalidDataException("Movement speed must be from 0.01 to 2.00.");

            foreach (ClickStep step in sequence.Steps)
            {
                ClickButton button;
                if (step == null || !TryParseButton(step.Button, out button) ||
                    step.DelayMs < 0 || step.DelayMs > MaxTimeMs ||
                    step.HoldMs < 1 || step.HoldMs > MaxTimeMs ||
                    step.EndX.HasValue != step.EndY.HasValue)
                    throw new InvalidDataException("The sequence contains an invalid button, timing, or drag endpoint.");
            }
        }
    }
}
