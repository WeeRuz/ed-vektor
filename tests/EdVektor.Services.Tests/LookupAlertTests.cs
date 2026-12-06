using System.Text.Json;
using EdVektor.Services.Alerts;
using EdVektor.Services.Systems;

namespace EdVektor.Services.Tests;

public class LookupAlertTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    private static EdsmSystem Edsm(int bodies, bool known = true, int? count = null) => new(known, bodies, 0, count, null, null, null);
    private static SpanshSystem Spansh(int? bodies, bool known = true) => new(known, bodies, null);

    [Fact]
    public void Spansh_three_against_edsm_one_is_two_missing_not_nothing()
    {
        var most = BodyKnowledge.MostBodies(null, 0, Edsm(1), Spansh(3));
        Assert.Equal(3, most);
        Assert.True(BodyKnowledge.EdsmLacks(Edsm(1), most));
        Assert.Equal(2, BodyKnowledge.EdsmMissing(Edsm(1), most));
        Assert.False(BodyKnowledge.SpanshLacks(Spansh(3), most));
        Assert.True(BodyKnowledge.SpanshKnowsMore(Edsm(1), Spansh(3)));
        Assert.False(BodyKnowledge.SpanshKnowsMore(Edsm(3), Spansh(3)));
        Assert.False(BodyKnowledge.SpanshKnowsMore(null, Spansh(3)));
    }

    [Fact]
    public void The_honk_still_counts()
    {
        var most = BodyKnowledge.MostBodies(10, 2, Edsm(1), Spansh(3));
        Assert.Equal(10, most);
        Assert.Equal(9, BodyKnowledge.EdsmMissing(Edsm(1), most));
        Assert.Equal(7, BodyKnowledge.SpanshMissing(Spansh(3), most));
    }

    [Fact]
    public void The_alert_is_told_once_per_numbers_and_respects_the_switch()
    {
        var w = new LookupAlerts();
        Assert.Null(w.Check("Sol", 1, Edsm(1), Spansh(3), _ => false, Now));
        var a = w.Check("Sol", 1, Edsm(1), Spansh(3), _ => true, Now);
        Assert.NotNull(a);
        Assert.Equal(AlertKind.SpanshKnowsMore, a!.Kind);
        Assert.Equal("+2", a.Value);
        Assert.Null(w.Check("Sol", 1, Edsm(1), Spansh(3), _ => true, Now));
        Assert.NotNull(w.Check("Sol", 1, Edsm(1), Spansh(4), _ => true, Now));
        Assert.Null(w.Check("Sol", 2, Edsm(3), Spansh(3), _ => true, Now));
    }

    [Fact]
    public void Edsm_with_bodies_and_spansh_only_knowing_the_system_is_told_once()
    {
        Assert.True(BodyKnowledge.EdsmKnowsMore(Edsm(4), Spansh(null)));
        Assert.True(BodyKnowledge.EdsmKnowsMore(Edsm(4), Spansh(2)));
        Assert.False(BodyKnowledge.EdsmKnowsMore(Edsm(4), Spansh(4)));
        Assert.False(BodyKnowledge.EdsmKnowsMore(Edsm(4), Spansh(null, known: false)));
        var w = new LookupAlerts();
        Assert.Null(w.CheckSpanshLacks("Sol", 1, Edsm(4), Spansh(null), _ => false, Now));
        var a = w.CheckSpanshLacks("Sol", 1, Edsm(4), Spansh(null), _ => true, Now);
        Assert.Equal(AlertKind.SpanshLacksBodies, a!.Kind);
        Assert.Equal("+4", a.Value);
        Assert.Null(w.CheckSpanshLacks("Sol", 1, Edsm(4), Spansh(null), _ => true, Now));
    }

    private static AlertContext Ctx(EdsmSystem? e, SpanshSystem? s)
    {
        var el = JsonDocument.Parse("""{ "event":"FSDJump", "timestamp":"2026-12-06T12:00:00Z" }""").RootElement.Clone();
        return new AlertContext("FSDJump", Now, el, null, new AlertFacts { Edsm = e, Spansh = s });
    }

    [Fact]
    public void Own_alerts_read_edsm_and_spansh_from_what_is_known()
    {
        var c = Ctx(Edsm(1), Spansh(3));
        Assert.Equal("1", AlertVariables.Read(new CustomVar { Key = "edsm.bodies" }, c)!.Value.Text);
        Assert.Equal("3", AlertVariables.Read(new CustomVar { Key = "spansh.bodies" }, c)!.Value.Text);
        Assert.Equal(true, AlertVariables.Read(new CustomVar { Key = "lookup.spanshmore" }, c)!.Value.Yes);
        Assert.Equal(2, AlertVariables.Read(new CustomVar { Key = "lookup.edsmmissing" }, c)!.Value.Number);
        // Nothing asked yet: no value, so a condition on it does not hold.
        Assert.Null(AlertVariables.Read(new CustomVar { Key = "edsm.bodies" }, Ctx(null, null)));
    }

    private static CustomAlertDef Def(params CustomCondition[] conditions) => new()
    {
        Name = "x", When = "FSDJump", Text = "Hi", Conditions = [.. conditions],
    };

    private static CustomCondition Yes(string key, ConditionJoin join = ConditionJoin.And, bool yes = true) =>
        new() { Var = new CustomVar { Key = key }, Op = yes ? CompareOp.IsYes : CompareOp.IsNo, Join = join };

    [Fact]
    public void And_needs_all_and_or_starts_a_new_group()
    {
        var c = Ctx(Edsm(1), Spansh(3)); // spansh.known yes, edsm.known yes, lookup.spanshmore yes, byyou no
        Assert.True(CustomTemplate.ConditionsHold(Def(), c));
        Assert.True(CustomTemplate.ConditionsHold(Def(Yes("edsm.known"), Yes("lookup.spanshmore")), c));
        Assert.False(CustomTemplate.ConditionsHold(Def(Yes("edsm.known"), Yes("edsm.byyou")), c));
        Assert.True(CustomTemplate.ConditionsHold(Def(Yes("edsm.known"), Yes("edsm.byyou", ConditionJoin.Or)), c));
        Assert.True(CustomTemplate.ConditionsHold(Def(Yes("edsm.byyou"), Yes("edsm.known", ConditionJoin.Or)), c));
        // (byyou and known) or (spanshmore and known): second group holds.
        Assert.True(CustomTemplate.ConditionsHold(Def(Yes("edsm.byyou"), Yes("edsm.known"), Yes("lookup.spanshmore", ConditionJoin.Or), Yes("spansh.known")), c));
        Assert.False(CustomTemplate.ConditionsHold(Def(Yes("edsm.byyou"), Yes("edsm.known", ConditionJoin.Or), Yes("edsm.byyou")), c));
    }

    [Fact]
    public void A_saved_single_condition_moves_into_the_list()
    {
        var def = Def();
        def.Condition = Yes("edsm.known");
        def.Normalize();
        Assert.Single(def.Conditions);
        Assert.Null(def.Condition);
    }

    [Fact]
    public void A_condition_can_compare_with_another_variable()
    {
        var more = new CustomCondition { Var = new CustomVar { Key = "edsm.bodies" }, Op = CompareOp.Above, Other = new CustomVar { Key = "spansh.bodies" } };
        Assert.True(CustomTemplate.ConditionsHold(Def(more), Ctx(Edsm(4), Spansh(2))));
        Assert.False(CustomTemplate.ConditionsHold(Def(more), Ctx(Edsm(2), Spansh(4))));
        Assert.False(CustomTemplate.ConditionsHold(Def(more), Ctx(Edsm(4), null)));
        var same = new CustomCondition { Var = new CustomVar { Key = "edsm.bodies" }, Op = CompareOp.Is, Other = new CustomVar { Key = "spansh.bodies" } };
        Assert.True(CustomTemplate.ConditionsHold(Def(same), Ctx(Edsm(3), Spansh(3))));
        var copy = more.Copy();
        Assert.Equal("spansh.bodies", copy.Other!.Key);
    }
}
