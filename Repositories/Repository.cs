using System.ComponentModel.DataAnnotations.Schema;
using System.Reflection;
using System.Text.RegularExpressions;
using Dapper;
using LedgerPro.Repositories.Interfaces;
using Microsoft.Extensions.Caching.Memory;

namespace LedgerPro.Repositories;

/// <summary>
/// Convention-based Dapper repository. A model can override its table name with
/// [Table("TableName")]. Its primary key is the property named {TypeName}Id,
/// or otherwise the first property ending in Id.
/// </summary>
public sealed class Repository<T> : IRepository<T> where T : class
{
    private readonly global::DbConnectionFactory _connectionFactory;
    private readonly IMemoryCache _cache;
    private readonly string _table;
    private readonly PropertyInfo _key;
    private readonly PropertyInfo[] _columns;
    private readonly string _allCacheKey;

    public Repository(global::DbConnectionFactory connectionFactory, IMemoryCache cache)
    {
        _connectionFactory = connectionFactory;
        _cache = cache;

        var type = typeof(T);
        var tableName = type.GetCustomAttribute<TableAttribute>()?.Name
            ?? (type.Name.EndsWith("s", StringComparison.Ordinal) ? type.Name : type.Name + "s");

        _table = QuoteIdentifier(tableName);
        _key = type.GetProperty(type.Name + "Id")
            ?? type.GetProperties().FirstOrDefault(p => p.Name.EndsWith("Id", StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"'{type.Name}' needs a primary-key property such as {type.Name}Id.");

        _columns = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0)
            .ToArray();

        _allCacheKey = $"generic-repository:{type.FullName}:all";
    }

    public async Task<IReadOnlyList<T>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        if (_cache.TryGetValue(_allCacheKey, out IReadOnlyList<T>? cached) && cached is not null)
            return cached;

        using var db = _connectionFactory.CreateConnection();
        var rows = (await db.QueryAsync<T>(new CommandDefinition(
            $"SELECT * FROM {_table} ORDER BY {QuoteIdentifier(_key.Name)} DESC",
            cancellationToken: cancellationToken))).AsList();

        _cache.Set(_allCacheKey, (IReadOnlyList<T>)rows,
            new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(2) });

        return rows;
    }

    public async Task<T?> GetByIdAsync(object id, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(id);
        using var db = _connectionFactory.CreateConnection();
        return await db.QuerySingleOrDefaultAsync<T>(new CommandDefinition(
            $"SELECT * FROM {_table} WHERE {QuoteIdentifier(_key.Name)} = @Id",
            new { Id = id }, cancellationToken: cancellationToken));
    }

    public async Task<int> AddAsync(T entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var insertColumns = _columns.Where(p => p != _key).ToArray();
        var names = string.Join(", ", insertColumns.Select(p => QuoteIdentifier(p.Name)));
        var parameters = string.Join(", ", insertColumns.Select(p => "@" + p.Name));

        using var db = _connectionFactory.CreateConnection();
        var id = await db.ExecuteScalarAsync<int>(new CommandDefinition(
            $"INSERT INTO {_table} ({names}) OUTPUT INSERTED.{QuoteIdentifier(_key.Name)} VALUES ({parameters})",
            entity, cancellationToken: cancellationToken));

        InvalidateCache();
        return id;
    }

    public async Task<bool> UpdateAsync(T entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var updateColumns = _columns.Where(p => p != _key).ToArray();
        var assignments = string.Join(", ", updateColumns.Select(p => $"{QuoteIdentifier(p.Name)} = @{p.Name}"));

        using var db = _connectionFactory.CreateConnection();
        var affected = await db.ExecuteAsync(new CommandDefinition(
            $"UPDATE {_table} SET {assignments} WHERE {QuoteIdentifier(_key.Name)} = @KeyValue",
            new DynamicParameters(entity).AlsoAdd("KeyValue", _key.GetValue(entity)),
            cancellationToken: cancellationToken));

        if (affected > 0) InvalidateCache();
        return affected > 0;
    }

    public async Task<bool> DeleteAsync(object id, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(id);
        using var db = _connectionFactory.CreateConnection();
        var affected = await db.ExecuteAsync(new CommandDefinition(
            $"DELETE FROM {_table} WHERE {QuoteIdentifier(_key.Name)} = @Id",
            new { Id = id }, cancellationToken: cancellationToken));

        if (affected > 0) InvalidateCache();
        return affected > 0;
    }

    private void InvalidateCache() => _cache.Remove(_allCacheKey);

    private static string QuoteIdentifier(string identifier)
    {
        if (!Regex.IsMatch(identifier, @"^[A-Za-z_][A-Za-z0-9_]*$"))
            throw new InvalidOperationException($"Unsafe SQL identifier: '{identifier}'.");
        return $"[{identifier}]";
    }
}

internal static class DynamicParametersExtensions
{
    public static DynamicParameters AlsoAdd(this DynamicParameters parameters, string name, object? value)
    {
        parameters.Add(name, value);
        return parameters;
    }
}
