using System.Collections.ObjectModel;
using EdVektor.App.Services;
using EdVektor.Services.Alerts;

namespace EdVektor.App.ViewModels;

/// <summary>
/// System › Alerts › Make your own alert: WHEN (journal events, "{SAAScanComplete}"), THEN a line with {1}, {2}... in
/// it; each number gets a box to pick what goes there. Optional: what the voice says instead, the toast's colour and
/// "only if". The preview fills the line in from your newest journal line of that event. What is typed is kept between
/// runs (<see cref="AlertSettings.Draft"/>).
/// </summary>
public sealed class CustomAlertBuilderViewModel : ObservableObject
{
    private readonly AlertService _alerts;
    private readonly AlertWatcher _watcher;
    private readonly Debounce _saveDraft;
    private readonly Debounce _refresh;
    private CustomAlertDef _def;
    private bool _loading;
    private IReadOnlyList<EventFieldInfo> _fields = [];
    private string _fieldsFor = "\0";

    public CustomAlertBuilderViewModel(AlertService alerts, AlertWatcher watcher)
    {
        _alerts = alerts;
        _watcher = watcher;
        _saveDraft = new Debounce(TimeSpan.FromMilliseconds(600), SaveDraft);
        _refresh = new Debounce(TimeSpan.FromMilliseconds(250), RefreshPreview);
        Tones =
        [
            new ToneOption(AlertTone.Info, "Cyan"), new ToneOption(AlertTone.Gold, "Gold"), new ToneOption(AlertTone.Good, "Green"),
            new ToneOption(AlertTone.Warn, "Yellow"), new ToneOption(AlertTone.Bad, "Red"),
        ];
        AddAndCommand = new RelayCommand(() => AddCondition(ConditionJoin.And));
        AddOrCommand = new RelayCommand(() => AddCondition(ConditionJoin.Or));
        SaveCommand = new RelayCommand(Save);
        NewCommand = new RelayCommand(() => Load(new CustomAlertDef(), null));
        TestCommand = new RelayCommand(() =>
        {
            if (Validate() is null) _alerts.Test(Example(Build(), out _));
        });
        _def = alerts.Settings.Draft?.Copy() ?? new CustomAlertDef();
        Load(_def, alerts.Settings.DraftEditing);
    }

    public static IReadOnlyList<AlertVariable> Variables => AlertVariables.All;
    public IReadOnlyList<ToneOption> Tones { get; }
    /// <summary>The own alert being changed; null when a new one is being made.</summary>
    public string? EditingId { get; private set; }
    public bool IsEditing => EditingId is not null;
    public string Heading => IsEditing ? "Change your alert" : "Make your own alert";
    public string SaveText => IsEditing ? "Save changes" : "Add alert";

    public string Name { get => _def.Name; set { if (_def.Name == value) return; _def.Name = value ?? ""; Changed(); OnPropertyChanged(); } }

    public string When
    {
        get => _def.When;
        set
        {
            if (_def.When == value) return;
            _def.When = value ?? "";
            Changed();
            OnPropertyChanged();
            OnPropertyChanged(nameof(EventsText));
        }
    }

    /// <summary>"Listens to: SAAScanComplete, Scan".</summary>
    public string EventsText => _def.Events.Count == 0 ? "Type an event, e.g. {SAAScanComplete}. Click an event in Logbook to copy it."
        : "Listens to: " + string.Join(", ", _def.Events);

    public string Text
    {
        get => _def.Text;
        set
        {
            if (_def.Text == value) return;
            _def.Text = value ?? "";
            SyncSlots();
            Changed();
            OnPropertyChanged();
        }
    }

    public string Speech
    {
        get => _def.Speech;
        set
        {
            if (_def.Speech == value) return;
            _def.Speech = value ?? "";
            SyncSlots();
            Changed();
            OnPropertyChanged();
        }
    }

    public ToneOption Tone
    {
        get => Tones.FirstOrDefault(t => t.Tone == _def.Tone) ?? Tones[0];
        set
        {
            if (value is null || _def.Tone == value.Tone) return;
            _def.Tone = value.Tone;
            Changed();
            OnPropertyChanged();
        }
    }

    /// <summary>One box per {n} in the lines.</summary>
    public ObservableCollection<SlotViewModel> Slots { get; } = [];
    public bool HasSlots => Slots.Count > 0;

    // ---- Only if ----

    /// <summary>The conditions, in order; each after the first is joined to the one before by and / or.</summary>
    public ObservableCollection<ConditionRowViewModel> ConditionRows { get; } = [];

    public static IReadOnlyList<JoinOption> Joins { get; } = [new(ConditionJoin.And, "and"), new(ConditionJoin.Or, "or")];

    public RelayCommand AddAndCommand { get; }
    public RelayCommand AddOrCommand { get; }

    /// <summary>The switch: on adds the first condition, off removes them all.</summary>
    public bool HasCondition
    {
        get => ConditionRows.Count > 0;
        set
        {
            if (HasCondition == value) return;
            if (value) AddCondition(ConditionJoin.And);
            else
            {
                ConditionRows.Clear();
                Changed();
                OnPropertyChanged();
            }
        }
    }

    private void AddCondition(ConditionJoin join)
    {
        var row = new ConditionRowViewModel(Changed, Remove) { Join = Joins.First(j => j.Join == join) };
        row.Slot.SetFields(_fields);
        row.OtherSlot.SetFields(_fields);
        ConditionRows.Add(row);
        RefreshRows();
        Changed();
        OnPropertyChanged(nameof(HasCondition));
    }

    private void Remove(ConditionRowViewModel row)
    {
        ConditionRows.Remove(row);
        RefreshRows();
        Changed();
        OnPropertyChanged(nameof(HasCondition));
    }

    private void RefreshRows()
    {
        for (var i = 0; i < ConditionRows.Count; i++) ConditionRows[i].IsFirst = i == 0;
    }

    // ---- Preview ----

    public string PreviewTitle { get; private set; } = "";
    public string PreviewText { get; private set; } = "";
    public string PreviewSpeech { get; private set; } = "";
    public string PreviewNote { get; private set; } = "";
    public bool IsInfo => _def.Tone == AlertTone.Info;
    public bool IsGold => _def.Tone == AlertTone.Gold;
    public bool IsGood => _def.Tone == AlertTone.Good;
    public bool IsWarn => _def.Tone == AlertTone.Warn;
    public bool IsBad => _def.Tone == AlertTone.Bad;

    /// <summary>What is missing before it can be added; null when it is complete.</summary>
    public string? Problem { get; private set; }
    public bool HasProblem => Problem is not null;

    public RelayCommand SaveCommand { get; }
    public RelayCommand NewCommand { get; }
    public RelayCommand TestCommand { get; }

    /// <summary>Starts changing the own alert <paramref name="def"/> (a copy: nothing changes until Save).</summary>
    public void Edit(CustomAlertDef def) => Load(def.Copy(), def.Id);

    /// <summary>The own alert with <paramref name="id"/> was removed: stop changing it.</summary>
    public void Removed(string id)
    {
        if (EditingId == id) Load(new CustomAlertDef(), null);
    }

    private void Load(CustomAlertDef def, string? editing)
    {
        _loading = true;
        _def = def;
        EditingId = editing;
        Slots.Clear();
        SyncSlots();
        ConditionRows.Clear();
        foreach (var c in def.Conditions)
        {
            var row = new ConditionRowViewModel(Changed, Remove);
            row.Load(c);
            row.Slot.SetFields(_fields);
            row.OtherSlot.SetFields(_fields);
            ConditionRows.Add(row);
        }
        RefreshRows();
        _loading = false;
        foreach (var n in new[]
                 {
                     nameof(Name), nameof(When), nameof(EventsText), nameof(Text), nameof(Speech), nameof(Tone), nameof(HasCondition),
                     nameof(EditingId), nameof(IsEditing), nameof(Heading), nameof(SaveText),
                 })
            OnPropertyChanged(n);
        Changed();
    }

    /// <summary>As many boxes as the highest {n}; boxes keep their choice when the line changes.</summary>
    private void SyncSlots()
    {
        var n = CustomTemplate.Slots(_def.Text, _def.Speech);
        while (_def.Vars.Count < n) _def.Vars.Add(new CustomVar { Key = DefaultVar(_def.Vars.Count) });
        while (Slots.Count > n) Slots.RemoveAt(Slots.Count - 1);
        while (Slots.Count < n)
        {
            var slot = new SlotViewModel(Slots.Count + 1, Changed);
            slot.Set(_def.Vars[Slots.Count]);
            slot.SetFields(_fields);
            Slots.Add(slot);
        }
        OnPropertyChanged(nameof(HasSlots));
    }

    /// <summary>A good first guess for {1}, {2}, {3}: the system, the body, its value.</summary>
    private static string DefaultVar(int index) => index switch
    {
        0 => "system.name",
        1 => "body.short",
        2 => "body.value",
        _ => AlertVariables.EventName,
    };

    private void Changed()
    {
        if (_loading) return;
        // The boxes write back into the alert.
        for (var i = 0; i < Slots.Count && i < _def.Vars.Count; i++)
        {
            _def.Vars[i].Key = Slots[i].Variable.Key;
            _def.Vars[i].Field = Slots[i].Field.Trim();
            _def.Vars[i].Decimals = Slots[i].ShowDecimals ? Slots[i].Decimals.Value : null;
        }
        _def.Conditions = [.. ConditionRows.Select(r => r.ToCondition())];
        Problem = Validate();
        OnPropertyChanged(nameof(Problem));
        OnPropertyChanged(nameof(HasProblem));
        foreach (var n in new[] { nameof(IsInfo), nameof(IsGold), nameof(IsGood), nameof(IsWarn), nameof(IsBad) }) OnPropertyChanged(n);
        _saveDraft.Later();
        _refresh.Later();
    }

    private string? Validate()
    {
        if (_def.Name.Trim().Length == 0) return "Give it a name: it is the toast's heading.";
        if (_def.Events.Count == 0) return "Type the event it listens to in When, e.g. {SAAScanComplete}.";
        if (CustomTemplate.Sanitize(_def.Text).Length == 0) return "Type the line it shows and says (words and numbers).";
        var fieldless = Slots.FirstOrDefault(s => s.NeedsField && s.Field.Trim().Length == 0);
        if (fieldless is not null) return $"Type the field name for {{{fieldless.Number}}}.";
        if (ConditionRows.FirstOrDefault(r => r.Slot.NeedsField && r.Slot.Field.Trim().Length == 0) is not null) return "Type the field name for Only if.";
        if (ConditionRows.FirstOrDefault(r => r.ShowValue && r.Value.Trim().Length == 0) is not null) return "Type the value for Only if.";
        if (ConditionRows.FirstOrDefault(r => r.ShowOther && r.OtherSlot.NeedsField && r.OtherSlot.Field.Trim().Length == 0) is not null) return "Type the field name for the variable Only if compares with.";
        return null;
    }

    private CustomAlertDef Build()
    {
        // The lines are cleaned (and get their full stop) before the preview, a test or being kept.
        var def = _def.Copy().Clean();
        def.Name = def.Name.Trim();
        def.Vars = [.. def.Vars.Take(CustomTemplate.Slots(def.Text, def.Speech))];
        return def;
    }

    private void Save()
    {
        Changed();
        if (Problem is not null) return;
        var def = Build();
        var list = _alerts.Settings.Custom;
        var at = EditingId is null ? -1 : list.FindIndex(d => d.Id == EditingId);
        if (at >= 0)
        {
            def.Id = EditingId!;
            list[at] = def;
        }
        else
        {
            def.Id = Guid.NewGuid().ToString("N")[..10];
            list.Add(def);
        }
        // A fresh builder for the next one.
        Load(new CustomAlertDef(), null);
        SaveDraft();
        _alerts.CustomChanged();
    }

    private void SaveDraft()
    {
        _alerts.Settings.Draft = _def.Copy();
        _alerts.Settings.DraftEditing = EditingId;
        _alerts.SettingsChanged();
    }

    private void RefreshPreview()
    {
        RefreshFields();
        var alert = Example(Build(), out var note);
        PreviewNote = note;
        PreviewTitle = alert.Title;
        PreviewText = alert.Text;
        PreviewSpeech = "Says: “" + alert.Speech + "”";
        foreach (var n in new[] { nameof(PreviewTitle), nameof(PreviewText), nameof(PreviewSpeech), nameof(PreviewNote) }) OnPropertyChanged(n);
    }

    /// <summary>
    /// The fields Event field can pick from: those of your newest journal line of each event in When (merged). Empty
    /// when none of them is in your journal yet; the box is typed in then.
    /// </summary>
    private void RefreshFields()
    {
        var events = _def.Events;
        var key = string.Join("|", events);
        if (key == _fieldsFor && _fields.Count > 0) return;
        _fieldsFor = key;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _fields = [.. _watcher.LatestEach(events).SelectMany(c => c.Fields()).Where(f => seen.Add(f.Path))];
        foreach (var slot in Slots) slot.SetFields(_fields);
        foreach (var row in ConditionRows) { row.Slot.SetFields(_fields); row.OtherSlot.SetFields(_fields); }
    }

    /// <summary>
    /// <paramref name="def"/> filled in from the newest journal line of its event, or from example values when there is
    /// none (the preview, and the Test button of an own alert in the list).
    /// </summary>
    public Alert Example(CustomAlertDef def, out string note)
    {
        var latest = _watcher.Latest(def.Events);
        if (latest is not null)
        {
            note = $"Filled in from your last {latest.Event}, {Format.Ago(latest.Time)}." +
                   (!CustomTemplate.ConditionsHold(def, latest) ? " Only if does not hold for it, so that one would not be told." : "");
            return CustomTemplate.Make(def, latest);
        }
        var examples = def.Vars.Select(v => (VarValue?)VarValue.Of(AlertVariables.Find(v.Key)?.Example ?? "?")).ToList();
        note = def.Events.Count == 0 ? "Example values." : $"No {def.Events[0]} in your journal yet: example values.";
        return new Alert(def.Kind, def.Kind.Title, CustomTemplate.Fill(def.Text, examples, false),
            CustomTemplate.Fill(def.Speech.Length > 0 ? def.Speech : def.Text, examples, true), def.Tone, null, DateTimeOffset.Now);
    }
}

/// <summary>One {n} box: which variable, and the field name for Event field.</summary>
public sealed class SlotViewModel(int number, Action changed) : ObservableObject
{
    private AlertVariable _variable = AlertVariables.All[0];
    private string _field = "";

    public int Number { get; } = number;
    public string Label => Number > 0 ? "{" + Number + "}" : "";

    public IReadOnlyList<AlertVariable> Variables => AlertVariables.All;

    public AlertVariable Variable
    {
        get => _variable;
        set
        {
            if (value is null || value == _variable) return;
            _variable = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(NeedsField));
            OnPropertyChanged(nameof(PickField));
            OnPropertyChanged(nameof(TypeField));
            OnPropertyChanged(nameof(ShowDecimals));
            OnPropertyChanged(nameof(Example));
            changed();
        }
    }

    public bool NeedsField => _variable.NeedsField;
    public string Example => "e.g. " + _variable.Example;

    public string Field
    {
        get => _field;
        set
        {
            if (_field == value) return;
            _field = value ?? "";
            OnPropertyChanged();
            if (!Fields.Any(f => Same(f.Path, _field))) ShowFields();
            OnPropertyChanged(nameof(SelectedField));
            OnPropertyChanged(nameof(ShowDecimals));
            changed();
        }
    }

    private IReadOnlyList<EventFieldInfo> _fields = [];

    /// <summary>
    /// The fields of the event to pick from (your last such journal line); a field set before that is not among them
    /// is kept on top. Updated in place, so the list keeps what is picked when the fields are read again.
    /// </summary>
    public ObservableCollection<FieldOption> Fields { get; } = [];

    /// <summary>Event field picks from a list (the event is in your journal); otherwise the field name is typed.</summary>
    public bool PickField => NeedsField && _fields.Count > 0;
    public bool TypeField => NeedsField && _fields.Count == 0;

    public FieldOption? SelectedField
    {
        get => Fields.FirstOrDefault(f => Same(f.Path, _field));
        set
        {
            if (value is not null) Field = value.Path;
        }
    }

    internal void SetFields(IReadOnlyList<EventFieldInfo> fields)
    {
        _fields = fields;
        ShowFields();
        OnPropertyChanged(nameof(PickField));
        OnPropertyChanged(nameof(TypeField));
        OnPropertyChanged(nameof(SelectedField));
        OnPropertyChanged(nameof(ShowDecimals));
    }

    private void ShowFields()
    {
        IReadOnlyList<EventFieldInfo> want = _field.Trim().Length > 0 && !_fields.Any(f => Same(f.Path, _field))
            ? [new EventFieldInfo(_field.Trim(), "not in your last one"), .. _fields]
            : _fields;
        for (var i = Fields.Count - 1; i >= 0; i--)
            if (!want.Any(w => Same(w.Path, Fields[i].Path))) Fields.RemoveAt(i);
        for (var i = 0; i < want.Count; i++)
        {
            var at = -1;
            for (var j = i; j < Fields.Count; j++)
                if (Same(Fields[j].Path, want[i].Path)) { at = j; break; }
            if (at < 0) Fields.Insert(i, new FieldOption(want[i].Path, want[i].Example) { IsNumber = want[i].IsNumber });
            else
            {
                if (at != i) Fields.Move(at, i);
                Fields[i].Example = want[i].Example;
                Fields[i].IsNumber = want[i].IsNumber;
            }
        }
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>How many decimals a number from Event field shows.</summary>
    public static IReadOnlyList<DecimalsOption> DecimalOptions { get; } =
    [
        new(null, "Auto"), new(0, "0 decimals"), new(1, "1 decimal"), new(2, "2 decimals"), new(3, "3 decimals"),
        new(CustomVar.AllDecimals, "All decimals"),
    ];

    private DecimalsOption _decimals = DecimalOptions[0];

    /// <summary>Only for values (not Only if), and only Event field: Event money is always whole credits.</summary>
    /// <summary>Shown when the field holds a number (or is typed, when the event is not in the journal to tell).</summary>
    public bool ShowDecimals => Number > 0 && _variable.Key == AlertVariables.EventField
                                && (TypeField ? _field.Trim().Length > 0 : SelectedField?.IsNumber == true);

    public DecimalsOption Decimals
    {
        get => _decimals;
        set
        {
            if (value is null || value == _decimals) return;
            _decimals = value;
            OnPropertyChanged();
            changed();
        }
    }

    internal void Set(CustomVar v)
    {
        _variable = AlertVariables.Find(v.Key) ?? AlertVariables.All[0];
        _field = v.Field;
        _decimals = DecimalOptions.FirstOrDefault(o => o.Value == v.Decimals) ?? DecimalOptions[0];
        OnPropertyChanged(nameof(Decimals));
        OnPropertyChanged(nameof(ShowDecimals));
        ShowFields();
        OnPropertyChanged(nameof(Variable));
        OnPropertyChanged(nameof(Field));
        OnPropertyChanged(nameof(SelectedField));
        OnPropertyChanged(nameof(ShowDecimals));
        OnPropertyChanged(nameof(NeedsField));
        OnPropertyChanged(nameof(PickField));
        OnPropertyChanged(nameof(TypeField));
        OnPropertyChanged(nameof(Example));
    }
}

public sealed record JoinOption(ConditionJoin Join, string Label)
{
    public override string ToString() => Label;
}

/// <summary>One "only if" line: and/or, the variable (with its field), how it compares, and the value compared with.</summary>
public sealed class ConditionRowViewModel : ObservableObject
{
    private readonly Action _changed;
    private OpOption _op;
    private JoinOption _join = CustomAlertBuilderViewModel.Joins[0];
    private string _value = "";
    private bool _first = true;

    public ConditionRowViewModel(Action changed, Action<ConditionRowViewModel> remove)
    {
        _changed = changed;
        _op = Ops[0];
        Slot = new SlotViewModel(0, changed);
        OtherSlot = new SlotViewModel(0, changed);
        RemoveCommand = new RelayCommand(() => remove(this));
    }

    public SlotViewModel Slot { get; }

    /// <summary>The variable compared with, when <see cref="UseVariable"/> is on.</summary>
    public SlotViewModel OtherSlot { get; }
    public RelayCommand RemoveCommand { get; }

    private bool _useVariable;

    /// <summary>Compare with another variable (e.g. bodies on EDSM is above bodies on Spansh) instead of a typed value.</summary>
    public bool UseVariable
    {
        get => _useVariable;
        set
        {
            if (_useVariable == value) return;
            _useVariable = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowValue));
            OnPropertyChanged(nameof(ShowOther));
            _changed();
        }
    }

    public bool ShowValue => NeedsValue && !_useVariable;
    public bool ShowOther => NeedsValue && _useVariable;

    public IReadOnlyList<OpOption> Ops { get; } =
    [
        new(CompareOp.Above, "is above"), new(CompareOp.Below, "is below"), new(CompareOp.Is, "is"), new(CompareOp.IsNot, "is not"),
        new(CompareOp.Contains, "contains"), new(CompareOp.IsYes, "is yes"), new(CompareOp.IsNo, "is no"),
    ];

    public IReadOnlyList<JoinOption> Joins => CustomAlertBuilderViewModel.Joins;

    /// <summary>The first line has no and/or; it shows "if".</summary>
    public bool IsFirst
    {
        get => _first;
        set
        {
            if (_first == value) return;
            _first = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowJoin));
        }
    }

    public bool ShowJoin => !_first;

    public JoinOption Join
    {
        get => _join;
        set
        {
            if (value is null || value == _join) return;
            _join = value;
            OnPropertyChanged();
            _changed();
        }
    }

    public OpOption Op
    {
        get => _op;
        set
        {
            if (value is null || value == _op) return;
            _op = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(NeedsValue));
            OnPropertyChanged(nameof(ShowValue));
            OnPropertyChanged(nameof(ShowOther));
            _changed();
        }
    }

    public bool NeedsValue => _op.Op is not (CompareOp.IsYes or CompareOp.IsNo);

    public string Value
    {
        get => _value;
        set
        {
            if (_value == value) return;
            _value = value ?? "";
            OnPropertyChanged();
            _changed();
        }
    }

    internal void Load(CustomCondition c)
    {
        Slot.Set(c.Var);
        _op = Ops.FirstOrDefault(o => o.Op == c.Op) ?? Ops[0];
        _join = CustomAlertBuilderViewModel.Joins.First(j => j.Join == c.Join);
        _value = c.Value;
        _useVariable = c.Other is not null;
        if (c.Other is { } other) OtherSlot.Set(other);
        foreach (var n in new[] { nameof(Op), nameof(Join), nameof(Value), nameof(NeedsValue), nameof(UseVariable), nameof(ShowValue), nameof(ShowOther) }) OnPropertyChanged(n);
    }

    internal CustomCondition ToCondition() => new()
    {
        Var = new CustomVar { Key = Slot.Variable.Key, Field = Slot.Field.Trim() },
        Op = _op.Op,
        Value = _value,
        Other = _useVariable && NeedsValue ? new CustomVar { Key = OtherSlot.Variable.Key, Field = OtherSlot.Field.Trim() } : null,
        Join = _join.Join,
    };
}

/// <summary>A field in Event field's list: its path, and what it held in your last journal line of the event.</summary>
public sealed class FieldOption(string path, string example) : ObservableObject
{
    private string _example = example;

    public string Path { get; } = path;

    /// <summary>The field held a number (the decimals choice is shown for it).</summary>
    public bool IsNumber { get; set; }

    public string Example
    {
        get => _example;
        set
        {
            if (_example == value) return;
            _example = value;
            OnPropertyChanged();
        }
    }
}

public sealed record DecimalsOption(int? Value, string Name)
{
    public override string ToString() => Name;
}

public sealed record ToneOption(AlertTone Tone, string Name)
{
    public override string ToString() => Name;
}

public sealed record OpOption(CompareOp Op, string Name)
{
    public override string ToString() => Name;
}
