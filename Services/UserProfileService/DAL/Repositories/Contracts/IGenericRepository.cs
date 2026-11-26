using System.Linq.Expressions;

namespace DAL.Repositories.Contracts;

public interface IGenericRepository<TEntity> where TEntity : class
{
    Task<IEnumerable<TEntity>> GetAllAsync();
    Task<TEntity> GetByIdAsync(int id);
    Task<TEntity> AddAsync(TEntity entity);
    Task UpdateAsync(TEntity entity);
    Task DeleteByIdAsync(int id);
    Task DeleteAsync(TEntity entity);
    Task<TEntity> CreateAsync(TEntity entity);
    
    IQueryable<TEntity> FindAll();
    Task<long> CountAsync(CancellationToken cancellationToken, Expression<Func<TEntity, bool>>? predicate = null);
    Task<IEnumerable<TEntity>> FindByCondition(Expression<Func<TEntity, bool>> predicate);
}
