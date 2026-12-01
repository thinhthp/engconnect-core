using System.Linq.Expressions;
using EngConnect.Entities.Entities;
using EngConnect.Repositories.Repositories.TutorProfile;
using EngConnect.Services.Services.TutorProfile.Filters;
using EngConnect.Services.Services.Tutors;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace EngConnect.Services.Tests.Services.Tutors;

public class TutorServiceTests
{
    [Fact]
    public async Task GetTutorsAsync_ReturnsOnlyConfirmedUsersFromApprovedTutorProfiles()
    {
        var profiles = Substitute.For<ITutorProfileRepository>();
        profiles.QueryAsync(Arg.Any<EngConnect.Repositories.Repositories.TutorProfile.Filters.TutorProfileQueryParameters>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((new List<EngConnect.Entities.Entities.TutorProfile>
            {
                new EngConnect.Entities.Entities.TutorProfile { TutorId = "confirmed" },
                new EngConnect.Entities.Entities.TutorProfile { TutorId = "unconfirmed" }
            }, 2)));
        var userManager = CreateUserManager();
        userManager.Users.Returns(new AsyncQueryable<ApplicationUser>(new[]
        {
            new ApplicationUser { Id = "confirmed", UserName = "Tutor", EmailConfirmed = true },
            new ApplicationUser { Id = "unconfirmed", EmailConfirmed = false },
            new ApplicationUser { Id = "not-in-profiles", EmailConfirmed = true }
        }));
        var sut = new TutorService(profiles, userManager);

        var result = await sut.GetTutorsAsync(new TutorProfileSearchFilter());

        Assert.Equal(2, result.TotalCount);
        Assert.Equal("confirmed", Assert.Single(result.Items).Id);
    }

    private static UserManager<ApplicationUser> CreateUserManager() => Substitute.For<UserManager<ApplicationUser>>(
        Substitute.For<IUserStore<ApplicationUser>>(),
        Options.Create(new IdentityOptions()),
        Substitute.For<IPasswordHasher<ApplicationUser>>(),
        Array.Empty<IUserValidator<ApplicationUser>>(),
        Array.Empty<IPasswordValidator<ApplicationUser>>(),
        Substitute.For<ILookupNormalizer>(),
        new IdentityErrorDescriber(),
        Substitute.For<IServiceProvider>(),
        Substitute.For<ILogger<UserManager<ApplicationUser>>>());

    private sealed class AsyncQueryable<T> : EnumerableQuery<T>, IAsyncEnumerable<T>, IQueryable<T>
    {
        private readonly IQueryProvider _provider;

        public AsyncQueryable(IEnumerable<T> enumerable) : base(enumerable) =>
            _provider = new AsyncQueryProvider<T>(((IQueryable)new EnumerableQuery<T>(enumerable)).Provider);

        public AsyncQueryable(Expression expression) : base(expression) =>
            _provider = new AsyncQueryProvider<T>(((IQueryable)new EnumerableQuery<T>(expression)).Provider);

        IQueryProvider IQueryable.Provider => _provider;

        public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
            new AsyncEnumerator<T>(this.AsEnumerable().GetEnumerator());
    }

    private sealed class AsyncQueryProvider<T> : IAsyncQueryProvider
    {
        private readonly IQueryProvider _inner;

        public AsyncQueryProvider(IQueryProvider inner) => _inner = inner;

        public IQueryable CreateQuery(Expression expression) =>
            (IQueryable)Activator.CreateInstance(typeof(AsyncQueryable<>).MakeGenericType(expression.Type.GetGenericArguments().First()), expression)!;

        public IQueryable<TElement> CreateQuery<TElement>(Expression expression) => new AsyncQueryable<TElement>(expression);

        public object? Execute(Expression expression) => _inner.Execute(expression);

        public TResult Execute<TResult>(Expression expression) => _inner.Execute<TResult>(expression);

        public TResult ExecuteAsync<TResult>(Expression expression, CancellationToken cancellationToken = default)
        {
            var resultType = typeof(TResult).GetGenericArguments()[0];
            var executionResult = typeof(IQueryProvider).GetMethods()
                .Single(method => method.Name == nameof(IQueryProvider.Execute) && method.IsGenericMethod)
                .MakeGenericMethod(resultType)
                .Invoke(_inner, new object[] { expression });
            return (TResult)typeof(Task).GetMethod(nameof(Task.FromResult))!
                .MakeGenericMethod(resultType)
                .Invoke(null, new[] { executionResult })!;
        }
    }

    private sealed class AsyncEnumerator<T>(IEnumerator<T> inner) : IAsyncEnumerator<T>
    {
        public T Current => inner.Current;
        public ValueTask<bool> MoveNextAsync() => new(inner.MoveNext());
        public ValueTask DisposeAsync()
        {
            inner.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
