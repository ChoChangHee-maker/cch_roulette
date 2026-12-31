using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace GiftPinball
{
    [DataContract]
    public sealed class DrawSession
    {
        public const int MaximumParticipants = 999;

        [DataMember] public int Participants { get; set; } = 10;
        [DataMember] public int PrizeCount { get; set; } = 10;
        [DataMember] public List<int> Preset { get; set; } = new List<int>();
        [DataMember] public List<int> Drawn { get; set; } = new List<int>();
        [DataMember(EmitDefaultValue = false)] public List<int> PlayerNumbers { get; set; }
        [DataMember(EmitDefaultValue = false)] public List<int> GiftNumbers { get; set; }
        [DataMember(EmitDefaultValue = false)] public int BoardSeed { get; set; }
        [DataMember(EmitDefaultValue = false)] public int DeviceSeed { get; set; }

        public bool Complete => Drawn.Count >= PrizeCount;
        public bool UsesPreset => Preset.Count != 0;
        public IEnumerable<int> PlayerOrder => PlayerNumbers == null || PlayerNumbers.Count == 0
            ? Enumerable.Range(1, Participants) : PlayerNumbers;
        public IEnumerable<int> GiftPool => GiftNumbers == null || GiftNumbers.Count == 0 ? PlayerOrder : GiftNumbers;
        public int PlayerAt(int turn) => PlayerNumbers == null || PlayerNumbers.Count == 0 ? turn + 1 : PlayerNumbers[turn];

        public bool PastOwnGift => HasOwnGift(Drawn);
        public bool PresetOwnGift => HasOwnGift(Preset);
        public bool PoolCanStart => PrizeCount > 1 || GiftPool.Any(gift => gift != PlayerAt(0));

        public bool CanDraw => EligibleGifts().Any();

        public IEnumerable<int> EligibleGifts()
        {
            if (Complete || PastOwnGift || PresetOwnGift)
                return Enumerable.Empty<int>();
            int turn = Drawn.Count;
            int player = PlayerAt(turn);
            if (UsesPreset)
                return new[] { Preset[turn] };

            int[] available = GiftPool.Except(Drawn).ToArray();
            if (PrizeCount - turn == 2 && available.Length == 2)
            {
                int next = PlayerAt(turn + 1);
                return available.Where(gift => gift != player && available.Any(other => other != gift && other != next));
            }
            return available.Where(gift => gift != player);
        }

        public void ClaimGift(int number)
        {
            if (!EligibleGifts().Contains(number))
                throw new InvalidOperationException("This number cannot be assigned to the current participant.");
            Drawn.Add(number);
        }
        private bool HasOwnGift(IReadOnlyList<int> gifts)
        {
            for (int index = 0; index < gifts.Count; index++)
            {
                if (PlayerAt(index) == gifts[index])
                    return true;
            }
            return false;
        }

        public bool IsValid()
        {
            return Participants >= 1 && Participants <= MaximumParticipants
                && PrizeCount >= 1 && PrizeCount <= Participants
                && ValidList(PlayerNumbers)
                && ValidList(GiftNumbers)
                && Preset != null && (Preset.Count == 0 || Preset.Count == PrizeCount)
                && Preset.Distinct().Count() == Preset.Count && !Preset.Except(GiftPool).Any()
                && Drawn != null && Drawn.Count <= PrizeCount && Drawn.Distinct().Count() == Drawn.Count
                && !Drawn.Except(GiftPool).Any()
                && (!UsesPreset || Preset.Take(Drawn.Count).SequenceEqual(Drawn));
        }

        private bool ValidList(List<int> numbers)
        {
            return numbers == null || numbers.Count == 0 || (numbers.Count == Participants
                && numbers.All(number => number >= 1 && number <= MaximumParticipants)
                && numbers.Distinct().Count() == numbers.Count);
        }
    }

    internal sealed class SessionStore
    {
        public static string DefaultFolder => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GiftPinball");

        private readonly string folder;
        private readonly string file;
        private readonly DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(DrawSession));

        public SessionStore(string folder)
        {
            this.folder = folder;
            file = Path.Combine(folder, "session.json");
        }

        public DrawSession Load()
        {
            try
            {
                using (var stream = File.OpenRead(file))
                {
                    var saved = serializer.ReadObject(stream) as DrawSession;
                    if (saved != null && saved.IsValid())
                        return saved;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SerializationException) { }
            catch (System.Xml.XmlException) { }
            return new DrawSession();
        }

        public void Save(DrawSession session)
        {
            Directory.CreateDirectory(folder);
            string staging = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    serializer.WriteObject(stream, session);
                    stream.Flush(true);
                }
                if (File.Exists(file))
                    File.Replace(staging, file, null);
                else
                    File.Move(staging, file);
            }
            finally
            {
                if (File.Exists(staging))
                    File.Delete(staging);
            }
        }
    }
}



