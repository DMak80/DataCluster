namespace DataCluster.Shared.Etcd.Client;

// Креды etcd в памяти процесса (arch/etcdnode/10-etcd-auth.md §2): единственная
// учётная запись — etcdnode + пароль; на диске кредов нет нигде.
// Пароль не включается в ToString, не логируется и не попадает в тексты
// исключений; живёт только в памяти процесса (10 §7 — перезапуск стирает память).
public sealed class EtcdCredentialStore
{
    private readonly object sync = new();
    private string? user;
    private string? password;

    // Креды установлены (TryGet вернёт true).
    public bool HasValue
    {
        get
        {
            lock (sync)
            {
                return password is not null;
            }
        }
    }

    // Установка кредов: true при установке или совпадении значения;
    // false, если уже установлено ДРУГОЕ значение (отказ без изменения —
    // 409-семантику решает обработчик API).
    public bool Set(string user, string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(user);
        ArgumentException.ThrowIfNullOrEmpty(password);
        lock (sync)
        {
            if (this.password is not null && (this.user != user || this.password != password))
            {
                return false;
            }

            this.user = user;
            this.password = password;
            return true;
        }
    }

    // Чтение кредов; false — не установлены (паролей в store нет).
    public bool TryGet(out string user, out string password)
    {
        lock (sync)
        {
            if (this.password is null)
            {
                user = string.Empty;
                password = string.Empty;
                return false;
            }

            user = this.user ?? string.Empty;
            password = this.password;
            return true;
        }
    }

    // Секрет намеренно не раскрывается (даже при установившихся cred'ах).
    public override string ToString() => "EtcdCredentialStore(<secret>)";
}
