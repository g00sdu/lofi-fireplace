// Полифил для record/init-аксессоров компилятору C# 9+
// В .NET Framework 4.8 этого типа нет — объявляем сами.
// В .NET 8 тип уже есть в рантайме — файл исключается через #if.
#if NET48
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit { }
}
#endif
