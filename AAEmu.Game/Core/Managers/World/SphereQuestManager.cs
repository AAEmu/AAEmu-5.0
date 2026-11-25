using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using AAEmu.Commons.Utils;
using AAEmu.Game.GameData;
using AAEmu.Game.IO;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Quests;
using AAEmu.Game.Models.Game.Quests.Acts;
using AAEmu.Game.Models.Game.World;

using NLog;

namespace AAEmu.Game.Core.Managers.World;

public class SphereQuestManager : Singleton<SphereQuestManager>, ISphereQuestManager
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    private Dictionary<uint, List<SphereQuest>> _sphereQuests;

    private readonly List<SphereQuestTrigger> _sphereQuestTriggers;
    private readonly List<SphereQuestTrigger> _tickTriggers = [];
    private readonly object _triggerGate = new();
    private QuestStarterSphereIndex _questStarters = new();
    private readonly List<Character> _characters = [];
    private readonly List<SphereQuestStarter> _entered = [];
    private Dictionary<uint, (uint World, Vector3 Position)> _previousPositions = [];
    private Dictionary<uint, (uint World, Vector3 Position)> _currentPositions = [];

    public SphereQuestManager()
    {
        _sphereQuestTriggers = new List<SphereQuestTrigger>();
    }

    public void Initialize()
    {
        TickManager.Instance.OnTick.Subscribe(Tick, TimeSpan.FromMilliseconds(500), true);
    }

    public void Load()
    {
        // Load sphere data
        _sphereQuests = LoadQuestSpheres();

        // Link quest starters to spheres
        _questStarters = new();
        foreach (var (componentId, sphereQuestList) in _sphereQuests)
        {
            // Get the relevant QuestComponentTemplate
            var questComponent = QuestManager.Instance.GetComponent(componentId);
            if (questComponent == null)
                continue;

            var sphereIdToAdd = SphereGameData.Instance.GetSphereIdFromQuest(questComponent.ParentQuestTemplate.Id);
            if (sphereIdToAdd <= 0)
                continue;
            
            foreach (var sphereQuest in sphereQuestList)
            {
                var newSphere = new SphereQuestStarter();
                newSphere.Sphere = sphereQuest;
                newSphere.QuestTemplateId = questComponent.ParentQuestTemplate.Id;
                newSphere.SphereId = sphereIdToAdd;
                foreach (var actTemplate in questComponent.ActTemplates)
                {
                    if (actTemplate is QuestActConAcceptSphere _)
                    {
                        _questStarters.Add(newSphere);
                        break;
                    }
                }
            }
        }
    }

    public void AddSphereQuestTrigger(SphereQuestTrigger trigger)
    {
        lock (_triggerGate)
        {
            foreach (var active in _sphereQuestTriggers)
                if (active.Owner == trigger.Owner && active.Quest == trigger.Quest && active.Sphere == trigger.Sphere && active.NpcTemplate == trigger.NpcTemplate)
                    return;
            _sphereQuestTriggers.Add(trigger);
        }
    }

    public int AddSphereQuestTriggers(ICharacter owner, Quest quest, uint componentId, uint npcTemplateId)
    {
        var res = 0;
        var spheres = GetQuestSpheres(componentId);
        if (spheres != null)
        {
            foreach (var sphere in spheres)
            {
                var sphereQuestTrigger = new SphereQuestTrigger
                {
                    Quest = quest,
                    Owner = owner,
                    Sphere = sphere,
                    TickRate = 500,
                    NpcTemplate = npcTemplateId
                };
                AddSphereQuestTrigger(sphereQuestTrigger);
                res++;
            }
        }
        return res;
    }

    public void RemoveSphereQuestTrigger(SphereQuestTrigger trigger)
    {
        lock (_triggerGate)
            _sphereQuestTriggers.Remove(trigger);
    }

    /// <summary>
    /// Removes all Sphere triggers for a specified player and quest
    /// </summary>
    /// <param name="ownerId">Player ID</param>
    /// <param name="questId">Quest to remove, use zero for all triggers of this player</param>
    public void RemoveSphereQuestTriggers(uint ownerId, uint questId)
    {
        lock (_triggerGate)
            _sphereQuestTriggers.RemoveAll(trigger => trigger.Owner.Id == ownerId && (questId == 0 || trigger.Quest.TemplateId == questId));
    }

    private void Tick(TimeSpan delta)
    {
        try
        {
            lock (_triggerGate)
            {
                _tickTriggers.Clear();
                _tickTriggers.AddRange(_sphereQuestTriggers);
            }
            foreach (var trigger in _tickTriggers)
                if (trigger.Owner?.Region?.HasPlayerActivity() == true)
                    trigger.Tick(delta);
            _tickTriggers.Clear();
            TickQuestStarters();
        }
        catch (Exception e)
        {
            Logger.Error(e, "Error in SphereQuestTrigger tick !");
        }
    }

    private void TickQuestStarters()
    {
        WorldManager.Instance.CopyCharactersTo(_characters);
        _currentPositions.Clear();
        foreach (var character in _characters)
        {
            var transform = character.Transform;
            if (character.Region == null || transform?.World == null)
                continue;
            var instance = WorldManager.Instance.GetWorld(transform.WorldId);
            if (instance == null)
                continue;
            var current = transform.World.Position;
            Vector3? previous = _previousPositions.TryGetValue(character.ObjId, out var last) && last.World == instance.Id
                ? last.Position : null;
            _currentPositions[character.ObjId] = (instance.Id, current);
            if (previous == current)
                continue;
            _questStarters.CollectEntered(instance.Name, previous, current, _entered);
            foreach (var starter in _entered)
                if (starter.Sphere.DbSphere == null || UnitRequirementsGameData.Instance.CanTriggerSphere(starter.Sphere.DbSphere, character))
                    QuestManager.Instance.DoOnEnterQuestStarterSphere(character, starter, previous.GetValueOrDefault());
        }
        (_previousPositions, _currentPositions) = (_currentPositions, _previousPositions);
        _characters.Clear();
    }

    public List<SphereQuest> GetQuestSpheres(uint componentId)
    {
        return _sphereQuests.GetValueOrDefault(componentId);
    }

    public List<SphereQuestTrigger> GetSphereQuestTriggers()
    {
        lock (_triggerGate)
            return [.. _sphereQuestTriggers];
    }

    /// <summary>
    /// LoadQuestSpheres by ZeromusXYZ
    /// Считываем все сферы из всех инстансов
    /// Read all spheres from all instances
    /// </summary>
    /// <returns></returns>
    private static Dictionary<uint, List<SphereQuest>> LoadQuestSpheres()
    {
        Logger.Info("Loading SphereQuest...");
        var worlds = WorldManager.Instance.GetWorlds();
        Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;

        var sphereQuests = new Dictionary<uint, List<SphereQuest>>();
        foreach (var world in worlds)
        {
            var worldLevelDesignDir = Path.Combine("game", "worlds", world.Name, "level_design", "zone");
            var pathFiles = ClientFileManager.GetFilesInDirectory(worldLevelDesignDir, "quest_sign_sphere.g", true);
            foreach (var pathFileName in pathFiles)
            {
                if (!uint.TryParse(Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(pathFileName))), out var zoneId))
                {
                    Logger.Warn($"Unable to parse zoneId from {pathFileName}");
                    continue;
                }
                var contents = ClientFileManager.GetFileAsString(pathFileName);
                if (string.IsNullOrWhiteSpace(contents))
                {
                    Logger.Warn($"{pathFileName} doesn't exists or is empty.");
                    continue;
                }
                Logger.Debug($"Loading {pathFileName}");

                var area = contents.ToLower().Split('\n').ToList();

                for (var i = 0; i < area.Count - 4; i++)
                {
                    var l0 = area[i + 0].Trim(' ').Trim('\t').Trim('\r'); // area
                    var l1 = area[i + 1].Trim(' ').Trim('\t').Trim('\r'); // qtype
                    var l2 = area[i + 2].Trim(' ').Trim('\t').Trim('\r'); // ctype
                    var l3 = area[i + 3].Trim(' ').Trim('\t').Trim('\r'); // pos
                    var l4 = area[i + 4].Trim(' ').Trim('\t').Trim('\r'); // radius
                    if (l0.StartsWith("area") && l1.StartsWith("qtype") && l2.StartsWith("ctype") && l3.StartsWith("pos") && l4.StartsWith("radius"))
                    {
                        try
                        {
                            var sphere = new SphereQuest();
                            sphere.WorldId = world.Name;
                            sphere.ZoneId = zoneId;
                            sphere.QuestId = uint.Parse(l1.Substring(6));
                            sphere.ComponentId = uint.Parse(l2.Substring(6));
                            var subLine = l3.Substring(4).Replace("(", "").Replace(")", "").Replace("x", "").Replace("y", "").Replace("z", "").Replace(" ", "");
                            var posString = subLine.Split(',');
                            if (posString.Length == 3)
                            {
                                // Parse the floats with NumberStyles.Float and CultureInfo.InvariantCulture or we get all sorts of 
                                // weird stuff with the decimal points depending on the user's language settings
                                var sphereX = float.Parse(posString[0], NumberStyles.Float, CultureInfo.InvariantCulture);
                                var sphereY = float.Parse(posString[1], NumberStyles.Float, CultureInfo.InvariantCulture);
                                var sphereZ = float.Parse(posString[2], NumberStyles.Float, CultureInfo.InvariantCulture);
                                sphere.Xyz = new Vector3(sphereX, sphereY, sphereZ);
                            }
                            sphere.Radius = float.Parse(l4.Substring(7), NumberStyles.Float, CultureInfo.InvariantCulture);
                            // конвертируем координаты из локальных в мировые, сразу при считывании из файла пути
                            // convert coordinates from local to world, immediately when reading the path from the file
                            sphere.Xyz = ZoneManager.ConvertToWorldCoordinates(zoneId, sphere.Xyz);
                            if (!sphereQuests.ContainsKey(sphere.ComponentId))
                            {
                                var sphereList = new List<SphereQuest>();
                                sphereList.Add(sphere);
                                sphereQuests.Add(sphere.ComponentId, sphereList);
                            }
                            else
                            {
                                sphereQuests[sphere.ComponentId].Add(sphere);
                            }
                            i += 4;
                        }
                        catch (Exception ex)
                        {
                            Logger.Error("Loading SphereQuest error!");
                            Logger.Fatal(ex);
                            throw;
                        }
                    }
                }
            }
        }
        return sphereQuests;
    }

    public List<SphereQuest> GetSpheresForQuest(uint questSphereQuestId)
    {
        var res = new List<SphereQuest>();

        foreach (var questSpheres in _sphereQuests.Values)
            res.AddRange(questSpheres.Where(x => x.QuestId == questSphereQuestId).ToList());

        return res;
    }
}
