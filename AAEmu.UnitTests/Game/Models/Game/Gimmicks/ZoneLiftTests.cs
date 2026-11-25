using System.Numerics;
using System.Xml.Linq;
using AAEmu.Game.Models.Game.Gimmicks;
using Xunit;

namespace AAEmu.UnitTests.Game.Models.Game.Gimmicks;

public class ZoneLiftTests
{
    private const string Graph = """
        <FlowGraph enabled="1">
          <Nodes>
            <Node Id="1" Class="Start"/>
            <Node Id="2" Class="Movement:MoveEntityTo"><Inputs Destination="5,5,20" Speed="4.5" EaseDistance="1"/></Node>
            <Node Id="3" Class="Time:Delay"><Inputs delay="6"/></Node>
            <Node Id="4" Class="Movement:MoveEntityTo"><Inputs Destination="5,5,10" Speed="4.5" EaseDistance="1"/></Node>
          </Nodes>
          <Edges>
            <Edge nodeOut="1" portOut="output" nodeIn="2" portIn="Start"/>
            <Edge nodeOut="2" portOut="DoneTrigger" nodeIn="3" portIn="in"/>
            <Edge nodeOut="3" portOut="out" nodeIn="4" portIn="Start"/>
          </Edges>
        </FlowGraph>
        """;

    [Fact]
    public void FlowGraphAppliesZoneOriginEasesStopsWaitsAndReturns()
    {
        var runner = new LiftRunner(LiftGraph.Parse(XElement.Parse(Graph)), new Vector3(1029, 2053, 10), new Vector2(1024, 2048));
        runner.AdvanceTo(1);
        Assert.InRange(runner.Z, 13f, 14f);
        Assert.Equal(4.5f, runner.Velocity.Z);
        runner.AdvanceTo(2.5);
        Assert.InRange(runner.Z, 19f, 20f);
        Assert.InRange(runner.Velocity.Z, 0.01f, 4.49f);
        runner.AdvanceTo(6);
        Assert.Equal(20f, runner.Z);
        Assert.Equal(Vector3.Zero, runner.Velocity);
        runner.AdvanceTo(11);
        Assert.True(runner.Velocity.Z < 0f);
        runner.AdvanceTo(20);
        Assert.Equal(10f, runner.Z);
        Assert.Equal(1029, runner.X);
        Assert.Equal(2053, runner.Y);
    }

    [Fact]
    public void InstantLogicCycleFallsBackToConfiguredLift()
    {
        var graph = XElement.Parse(Graph);
        graph.Element("Nodes").Add(new XElement("Node", new XAttribute("Id", 5), new XAttribute("Class", "Logic:Any")));
        graph.Element("Edges").Add(new XElement("Edge", new XAttribute("nodeOut", 5), new XAttribute("portOut", "out"),
            new XAttribute("nodeIn", 5), new XAttribute("portIn", "in")));
        Assert.Null(LiftGraph.Parse(graph));
    }
}
