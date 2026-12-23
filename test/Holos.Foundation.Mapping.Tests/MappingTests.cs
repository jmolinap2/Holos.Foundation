using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Holos.Tests;

public class Customer
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public string? Secret { get; set; }
}

public class CustomerDto
{
    public int Id { get; set; }
    public required string Label { get; set; }
    public string? Secret { get; set; }
}

public record Order(int Id, Customer Customer);

public class Line { public string Sku { get; set; } = ""; public int Quantity { get; set; } }
public class LineDto { public string Sku { get; set; } = ""; public int Quantity { get; set; } }
public class Parent { public int Id { get; set; } public IEnumerable<Line>? Lines { get; set; } }
public class ParentDto { public int Id { get; set; } public List<LineDto> Lines { get; set; } = []; }

public class MappingTests
{
    private readonly Customer customer = new() { Id = 7, Name = "Ana", Secret = "private" };

    [Fact]
    public void Registry_can_discover_object_and_list_mappings()
    {
        var adapter = typeof(CustomerMapRegistryAdapter);
        Assert.True(adapter.IsDefined(typeof(Riok.Mapperly.Abstractions.MapperAttribute), false));
        var methods = adapter.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        Assert.Equal(3, methods.Length);
        var update = methods.Single(m => m.ReturnType == typeof(void));
        var target = update.GetParameters()[1];
        Assert.Equal(typeof(CustomerDto), target.ParameterType);
        Assert.True(target.IsDefined(typeof(Riok.Mapperly.Abstractions.MappingTargetAttribute), false));
        var dto = CustomerMapRegistryAdapter.Map(customer);
        dto.Id = 0;
        CustomerMapRegistryAdapter.Update(customer, dto);
        Assert.Equal(7, dto.Id);
    }

    [Fact]
    public void List_adapter_preserves_order_nulls_and_independent_destinations()
    {
        var list = CustomerMapRegistryAdapter.MapList([customer, null!, new Customer { Id = 8, Name = "Eva" }, customer]);
        Assert.Equal(4, list.Count);
        Assert.Equal("Ana", list[0].Label);
        Assert.Null(list[0].Secret);
        Assert.Null(list[1]);
        Assert.Equal(8, list[2].Id);
        Assert.NotSame(list[0], list[3]);
        Assert.Empty(CustomerMap.MapList([]));
        Assert.Throws<ArgumentNullException>(() => CustomerMap.MapList(null!));
    }

    [Fact]
    public void List_reuse_resizes_and_replaces_null_slots()
    {
        var first = new CustomerDto { Label = "old", Secret = "keep" };
        List<CustomerDto> buffer = [first, null!];
        CustomerMap.MapListInto([customer, customer, null!, customer], buffer);
        Assert.Equal(4, buffer.Count);
        Assert.Same(first, buffer[0]);
        Assert.Equal("keep", first.Secret);
        Assert.Equal("Ana", buffer[1].Label);
        Assert.Null(buffer[2]);
        Assert.Equal(7, buffer[3].Id);
        CustomerMap.MapListInto([null!], buffer);
        Assert.Null(Assert.Single(buffer));
        CustomerMap.MapListInto([], buffer);
        Assert.Empty(buffer);
    }

    [Fact]
    public void Filter_reuses_only_matching_positions_and_trims_the_tail()
    {
        var first = new CustomerDto { Label = "old", Secret = "keep" };
        List<CustomerDto> buffer = [first, null!];
        List<Customer> rows = [new() { Id = 1, Name = "skip" }, customer,
            new() { Id = 8, Name = "Eva" }, null!];
        CustomerMap.MapWhereInto(rows, buffer, static c => c is null || c.Id > 1);
        Assert.Equal(3, buffer.Count);
        Assert.Same(first, buffer[0]);
        Assert.Equal("Ana", first.Label);
        Assert.Equal("keep", first.Secret);
        Assert.Equal("Eva", buffer[1].Label);
        Assert.Null(buffer[2]);
        CustomerMap.MapWhereInto(rows, buffer, static c => c?.Id == 8);
        Assert.Same(first, Assert.Single(buffer));
        Assert.Equal("Eva", first.Label);
        CustomerMap.MapWhereInto(rows, buffer, static _ => false);
        Assert.Empty(buffer);
    }

    [Fact]
    public void Creates_only_selected_members()
    {
        var dto = Assert.Single(CustomerMap.MapMany([customer]));
        Assert.Equal(7, dto.Id);
        Assert.Equal("Ana", dto.Label);
        Assert.Null(dto.Secret);
        Assert.Empty(CustomerMap.MapMany([]));
        Assert.Equal("Ana", OrderMap.Map(new Order(1, customer)).Label);
        Assert.Equal("Ana", OrderYamlMap.Map(new Order(1, customer)).Label);
    }

    [Fact]
    public void Reuses_existing_objects_and_checks_capacity_before_writing()
    {
        var existing = new CustomerDto { Label = "", Secret = "local" };
        CustomerDto[] buffer = [existing];
        Assert.Throws<ArgumentException>(() => CustomerMap.MapManyInto([customer, customer], buffer));
        Assert.Equal(0, existing.Id);
        CustomerMap.MapManyInto([customer], buffer);
        Assert.Same(existing, buffer[0]);
        Assert.Equal("Ana", existing.Label);
        Assert.Equal("local", existing.Secret);
    }

    private sealed class Customers : DbContext
    {
        public DbSet<Customer> Items => Set<Customer>();
        protected override void OnConfiguring(DbContextOptionsBuilder options)
            => options.UseSqlite("Data Source=:memory:");
    }

    [Fact]
    public void Projection_selects_only_mapped_columns_in_sqlite()
    {
        using var db = new Customers();
        db.Database.OpenConnection();
        db.Database.EnsureCreated();
        db.Add(customer);
        db.SaveChanges();
        var query = db.Items.Select(CustomerMap.Projection);
        Assert.DoesNotContain("Secret", query.ToQueryString());
        Assert.Equal("Ana", query.Single().Label);
    }

    [Fact]
    public void Nested_mapping_enumerates_once_and_replaces_the_previous_list()
    {
        var passes = 0;
        IEnumerable<Line> Stream()
        {
            passes++;
            yield return new Line { Sku = "A" };
            yield return new Line { Sku = "B" };
        }

        var parent = new Parent { Lines = Stream() };
        var dto = ParentMap.Map(parent);
        Assert.Equal(1, passes);
        var original = dto.Lines;
        parent.Lines = new List<Line> { new() { Sku = "C" } };
        ParentMap.MapInto(parent, ref dto);
        Assert.Equal(["A", "B"], original.Select(x => x.Sku));
        Assert.Equal("C", Assert.Single(dto.Lines).Sku);
        parent.Lines = null;
        ParentMap.MapInto(parent, ref dto);
        Assert.Empty(dto.Lines);
    }

    [Fact]
    public void Nested_collections_are_mapped_with_the_element_map()
    {
        var parent = new Parent { Id = 3, Lines = [new Line { Sku = "A", Quantity = 2 }, new Line { Sku = "B", Quantity = 5 }] };
        var dto = ParentMap.Map(parent);
        Assert.Equal([("A", 2), ("B", 5)], dto.Lines.Select(l => (l.Sku, l.Quantity)));
        Assert.Empty(ParentMap.Map(new Parent { Id = 4, Lines = null }).Lines);
        ParentMap.MapInto(parent, ref dto);
        Assert.Equal(2, dto.Lines.Count);
    }
}
