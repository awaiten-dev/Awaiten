using Awaiten;

using CoffeeShop.Root shop = new();
shop.Resolve<Espresso>();

public sealed class Espresso;

[Container]
[Singleton<Espresso>]
public static partial class CoffeeShop;
