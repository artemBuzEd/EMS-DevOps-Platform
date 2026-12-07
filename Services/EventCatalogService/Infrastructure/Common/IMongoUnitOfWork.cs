using Domain.Interfaces;
using MongoDB.Driver;

namespace Infrastructure.Common;

public interface IMongoUnitOfWork : IUnitOfWork
{
    IClientSessionHandle Session { get; }
}
