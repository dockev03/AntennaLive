using AntennaLive.Core;
using Dapper;

namespace AntennaLive.Data;

/// <summary>Modèles d'émission (CON-21) : un nom unique (sans tenir compte de la casse), des emplacements toujours écrits en entier.</summary>
public sealed class ClockRepository(StudioDatabase database)
{
    private sealed class TemplateRow
    {
        public long Id { get; set; }
        public string Name { get; set; } = "";
        public long TargetTicks { get; set; }
    }

    private sealed class SlotRow
    {
        public long TemplateId { get; set; }
        public long Kind { get; set; }
        public string Label { get; set; } = "";
        public long DurationTicks { get; set; }
        public long? CategoryId { get; set; }
    }

    /// <summary>Par ordre alphabétique ; un emplacement d'un type inconnu est ignoré.</summary>
    public Task<IReadOnlyList<ClockTemplate>> ListAsync(CancellationToken token) =>
        database.RunAsync<IReadOnlyList<ClockTemplate>>(connection =>
        {
            var slots = connection.Query<SlotRow>("""
                SELECT template_id AS TemplateId, kind, label, duration_ticks AS DurationTicks, category_id AS CategoryId
                FROM clock_slot ORDER BY template_id, position
                """).Where(row => Enum.IsDefined((ClockSlotKind)row.Kind)).ToLookup(row => row.TemplateId);
            return [.. connection.Query<TemplateRow>("""
                SELECT id, name, target_ticks AS TargetTicks FROM clock_template ORDER BY name COLLATE NOCASE
                """).Select(row => new ClockTemplate(row.Id, row.Name, TimeSpan.FromTicks(row.TargetTicks),
                    [.. slots[row.Id].Select(slot => new ClockSlot((ClockSlotKind)slot.Kind, slot.Label,
                        TimeSpan.FromTicks(slot.DurationTicks), slot.CategoryId))]))];
        }, token);

    /// <summary>Crée le modèle (id 0), ou remplace celui qui porte cet id. Nul si le modèle a été supprimé entre-temps.</summary>
    /// <exception cref="ArgumentException">Données hors limites, ou nom déjà pris par un autre modèle.</exception>
    public Task<ClockTemplate?> SaveAsync(ClockTemplate template, CancellationToken token)
    {
        string name = template.Name.Trim();
        if (name.Length is 0 or > ClockTemplate.MaxNameLength || template.Target <= TimeSpan.Zero ||
            template.Target > ClockTemplate.MaxTarget || template.Slots.Count > ClockTemplate.MaxSlots ||
            template.Slots.Any(Invalid))
            throw new ArgumentException("Invalid clock template.", nameof(template));

        return database.RunAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            long id = template.Id;
            if (id == 0)
            {
                if (connection.ExecuteScalar<long>("SELECT COUNT(*) FROM clock_template WHERE name = @name", new { name }, transaction) > 0)
                    throw new ArgumentException("Name already used.", nameof(template));
                id = connection.ExecuteScalar<long>(
                    "INSERT INTO clock_template(name, target_ticks) VALUES (@name, @ticks) RETURNING id",
                    new { name, ticks = template.Target.Ticks }, transaction);
            }
            else
            {
                if (connection.ExecuteScalar<long>("SELECT COUNT(*) FROM clock_template WHERE name = @name AND id <> @id",
                        new { name, id }, transaction) > 0)
                    throw new ArgumentException("Name already used.", nameof(template));
                if (connection.Execute("UPDATE clock_template SET name = @name, target_ticks = @ticks WHERE id = @id",
                        new { id, name, ticks = template.Target.Ticks }, transaction) != 1)
                    return null;
                connection.Execute("DELETE FROM clock_slot WHERE template_id = @id", new { id }, transaction);
            }
            int position = 0;
            foreach (var slot in template.Slots)
                connection.Execute("""
                    INSERT INTO clock_slot(template_id, position, kind, label, duration_ticks, category_id)
                    VALUES (@id, @position, @kind, @label, @ticks, (SELECT id FROM category WHERE id = @category))
                    """, new
                {
                    id,
                    position = position++,
                    kind = (int)slot.Kind,
                    label = slot.Label.Trim(),
                    ticks = slot.Duration.Ticks,
                    category = slot.CategoryId
                }, transaction);
            transaction.Commit();
            return template with { Id = id, Name = name };
        }, token);
    }

    public Task<bool> DeleteAsync(long id, CancellationToken token) =>
        database.RunAsync(connection => connection.Execute("DELETE FROM clock_template WHERE id = @id", new { id }) > 0, token);

    private static bool Invalid(ClockSlot slot) =>
        !Enum.IsDefined(slot.Kind) || slot.Label.Trim().Length is 0 or > ClockTemplate.MaxLabelLength ||
        slot.Duration < TimeSpan.Zero || slot.Duration > ClockTemplate.MaxTarget ||
        (slot.Kind == ClockSlotKind.Chronicle && slot.Duration == TimeSpan.Zero);
}
