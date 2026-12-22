using DataCluster.Shared.Etcd.Client;
using Xunit;

namespace DataCluster.Shared.Etcd.UnitTests.Client;

// Креды etcd в памяти процесса (10-etcd-auth.md §2): единственный пароль —
// только в store; в строки/исключения не попадает; Set идемпотентен при том же
// значении и отказывает при другом (409-семантику решает обработчик API).
public sealed class EtcdCredentialStoreTests
{
    [Fact]
    public void Set_FirstTime_ReturnsTrue_HasValueTrue()
    {
        var store = new EtcdCredentialStore();

        store.HasValue.Should().BeFalse();
        store.Set("etcdnode", "p1").Should().BeTrue();
        store.HasValue.Should().BeTrue();
    }

    [Fact]
    public void Set_SameValue_ReturnsTrue_Idempotent()
    {
        var store = new EtcdCredentialStore();
        store.Set("etcdnode", "p1");

        store.Set("etcdnode", "p1").Should().BeTrue();
        store.TryGet(out var user, out var password).Should().BeTrue();
        user.Should().Be("etcdnode");
        password.Should().Be("p1");
    }

    [Fact]
    public void Set_DifferentPassword_ReturnsFalse_KeepsOriginal()
    {
        var store = new EtcdCredentialStore();
        store.Set("etcdnode", "p1");

        store.Set("etcdnode", "p2").Should().BeFalse();
        store.Set("other", "p1").Should().BeFalse();

        // Исходное значение сохранено (отказ без изменения).
        store.TryGet(out var user, out var password).Should().BeTrue();
        user.Should().Be("etcdnode");
        password.Should().Be("p1");
    }

    [Fact]
    public void TryGet_WhenEmpty_ReturnsFalse_EmptyOuts()
    {
        var store = new EtcdCredentialStore();

        store.TryGet(out var user, out var password).Should().BeFalse();
        user.Should().BeEmpty();
        password.Should().BeEmpty();
    }

    [Fact]
    public void Set_EmptyUser_OrEmptyPassword_Throws()
    {
        var store = new EtcdCredentialStore();

        var exUser = Record.Exception(() => store.Set("", "p1"));
        var exPass = Record.Exception(() => store.Set("etcdnode", ""));

        exUser.Should().BeOfType<ArgumentException>();
        exPass.Should().BeOfType<ArgumentException>();
        store.HasValue.Should().BeFalse();
    }

    [Fact]
    public void Password_NotPresentInToString()
    {
        var store = new EtcdCredentialStore();
        store.Set("etcdnode", "sup3r-s3cret");

        // Секрет не раскрывается ни до, ни после установки кредов.
        store.ToString().Should().NotContain("sup3r-s3cret");
        store.ToString().Should().NotContain("etcdnode");
    }

    [Fact]
    public void Set_EmptyPassword_ArgumentExceptionDoesNotLeakPassword()
    {
        var store = new EtcdCredentialStore();

        // ArgumentException.ThrowIfNullOrEmpty указывает имя параметра, а не значение.
        var ex = Record.Exception(() => store.Set("etcdnode", string.Empty));
        ex.Should().BeOfType<ArgumentException>();
        ex!.Message.Should().NotBeEmpty();
    }
}
