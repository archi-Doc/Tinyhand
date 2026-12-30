# NativeAOT

Tinyhand の formatter と型識別子のアダプターは、コンパイル時に型引数を確定させて登録します。実行時の `MakeGenericType`、式ツリーのコンパイル、リフレクションによるコンストラクター呼び出しは使用しません。

## アプリケーションの設定

.NET 11 / C# 14 以降を使用し、アプリケーションのプロジェクトに次を指定します。

```xml
<PropertyGroup>
  <PublishAot>true</PublishAot>
</PropertyGroup>
```

NuGet パッケージには Source Generator が含まれます。リポジトリのプロジェクトを直接参照する場合は、`NativeAotTest.csproj` と同様に `TinyhandGenerator` を Analyzer として参照してください。

```sh
dotnet publish MyApplication.csproj -c Release -r win-x64
# Linux 上では -r linux-x64 を使用
```

各 OS のネイティブコンパイラーが必要です。前提条件は [.NET Native AOT の公式ドキュメント](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/)を参照してください。生成された登録コードは ModuleInitializer から呼び出されるため、.NET NativeAOT で初期化メソッドを手動で呼ぶ必要はありません。

## 登録対象

Source Generator は、Tinyhand に渡される型と、その型が必要とする型（モデルのメンバー、Union の派生型、コレクションの要素）の formatter を登録します。0.155.0 からは、ソースコードに名前があるだけの型は登録しません。次の型を起点にします。

| 起点 | 例 |
| --- | --- |
| 宣言したモデル | `[TinyhandObject]`、`[TinyhandUnion]`、`ITinyhandSerializable<T>` |
| Tinyhand またはライブラリの、ジェネリックなメソッドと型の型引数 | `TinyhandSerializer.Serialize(list)`、`ITinyhandFormatter<List<Person>>`、`library.Save(list)` |
| そのメソッドと型の宣言のうち、型引数を含む型 | `void SaveAll<T>(List<T> values)` の `List<T>` |
| `typeof` の型 | `typeof(List<Person>)`。`typeof(T)` は、比較・名前の取得・.NET の静的メソッドの引数にだけ使う場合を除く |
| ライブラリの属性を付けたメンバーの型と、属性を付けた型の public メンバーの型 | `[SimpleOption]` のプロパティ、`[NetService]` のインターフェース |
| `[assembly: TinyhandRegister(typeof(...))]` の型 | |

「ライブラリ」は、参照しているアセンブリのうち、.NET と、Tinyhand 自身が参照するもの（`Arc.Collections` など）を除いたものです。Tinyhand を参照しないアセンブリも、そのインターフェースを別のライブラリが Tinyhand で実装していれば型を渡せるため、含みます。Microsoft.Extensions と ASP.NET Core では、インターフェースと抽象クラスのメンバーだけが対象です。属性の行と、下の「型が実行時にしか決まらない使い方」では、Tinyhand を直接または間接に参照するアセンブリ（途中の参照がコンパイラーに渡らないものを除く）と、同じソリューションの別プロジェクト（コンパイラーに渡る参照アセンブリからは、Tinyhand を使うかどうかが分からない）だけがライブラリです。

型引数が `T` のままの場合は、`T` を宣言したメソッドや型の使用箇所へさかのぼり、確定した型を登録します。たとえば `Save<T>(T value) => TinyhandSerializer.Serialize(new List<T> { value })` があり、`Save(person)` と呼んでいれば、`List<Person>` を登録します。補助メソッドを何段重ねても、インターフェースや基底クラス経由の呼び出しでも同じです。`Table<T>` が `Table<List<T>>` を返すメンバーを持つ場合のように、さかのぼるたびに型が大きくなる使い方は終わりがないため、2 回まで（1 つの型やメソッドで数が多すぎる場合は 1 回だけ）たどります。

他の Source Generator が生成するコードは見えません。そのため型を決められない呼び出しがあるときは、制約を満たす候補をすべてたどり、その呼び出しを含むメンバーに名前がある型と、属性を付けたフィールド・プロパティの型も登録します。

型が実行時にしか決まらない使い方がプロジェクトにある場合は、そのプロジェクトのソースコードに名前がある型をすべて登録します。生成された `Tinyhand.StaticRegistration.g.cs` の先頭のコメントに、原因となった使い方を出力します。

- `TinyhandTypeIdentifier` の、型引数のないメソッド（`GetTypeIdentifier(Type)`、`TryDeserialize(identifier, data)` など）を使う
- `MethodInfo.MakeGenericMethod`、または `typeof(...)` 以外の値に対する `Type.MakeGenericType` を使う
- Tinyhand に型引数を渡すジェネリック型（またはそのインターフェース）や、ライブラリのジェネリック型を、`typeof(Store<>)` のように開いたまま使う
- Tinyhand やライブラリのジェネリックメソッドに `dynamic` の値を渡す、または `typeof(TinyhandSerializer)` を引数にして呼び出しを組み立てる
- Tinyhand に型引数を渡すジェネリックメソッドが、別アセンブリのメソッドを実装・オーバーライドするか、別アセンブリの属性を持つ（xUnit の `[Theory]` など）。ライブラリのメソッドの場合は、`List<T>` のように `T` を含む別の型を渡すときだけ
- そのジェネリックメソッドが、名前を書かずに呼び出されるもの（コレクション初期化子の `Add`、`CollectionBuilder` 属性で指定したメソッド、`Deconstruct`、クエリ式の `Select`、拡張演算子など）である

次の型はソースから特定できません。明示してください。登録がなければ `FormatterNotRegisteredException` が発生し、例外のメッセージに追加する行が含まれます。ただし `TinyhandTypeIdentifier` の `Try...` メソッドは例外を出さず、既定値を返します。

- 別アセンブリのメソッドの内部でのみ使う型
- `object` やリフレクションで得た `Type` として別アセンブリに渡し、そこで型を調べる場合の、コレクション・配列・列挙型
- 別のプロジェクトのソースコードにだけ名前がある型を、`TinyhandTypeIdentifier` の型引数のないメソッドで扱う場合の、その型
- 他の Source Generator が生成するコード（Razor コンポーネントなど）の中だけでシリアライズする、コレクション・配列・列挙型
- .NET のインターフェースや、Microsoft.Extensions・ASP.NET Core の抽象クラス以外のメソッドだけを通して、Tinyhand を使う別アセンブリに渡す型
- ライブラリの 1 つの型から、500 種類を超える型を経由しないと届かない型
- `Table<T>` から `Table<List<T>>` を作るメンバーを何度も重ねて呼び出し、ソースコードのどこにも確定した形で現れない型

```csharp
using Tinyhand;
using System.Collections.Generic;

[assembly: TinyhandRegister(typeof(Dictionary<string, Envelope<int>>))]

[TinyhandObject]
public partial class Envelope<T>
{
    [Key(0)] public T Value { get; set; } = default!;
}
```

`TinyhandRegister` はアセンブリに複数指定できます。`typeof(Envelope<>)` のように型引数が未指定の型は登録できません。実行時に初めて決まる任意の型を動的に生成するフォールバックはありません。独自 formatter は、型引数を確定させて `GeneratedResolver.Instance.SetFormatter<T>(formatter)` で登録します。組み込み formatter の置き換えにはカスタム resolver を使用してください。

private な型を登録するために、その型を参照できる包含型へ登録メソッドを生成する場合があります。包含型はすべて `partial` にしてください。

`[TinyhandObject(External = true)]` は実装の生成を外部へ委譲します。この属性だけでは `RegisterObject<T>()` を生成しません。入力ソースまたは参照アセンブリで `ITinyhandSerializable<T>`、`ITinyhandReconstructable<T>`、`ITinyhandCloneable<T>` のすべてを自己型で実装している場合は登録します。ValueLink の所有クラスなど、同時に実行する別ジェネレーターが実装する型は、その提供元による登録を利用します。未使用の空の External 型は登録せず、メンバーや Union の依存型探索は継続します。`External` と `AddImmutable` を併記しても、生成されない `Immutable` 型への登録は出力しません。

External 型を `TinyhandRegister` で明示しても、この責任分担は変わりません。3つのインターフェースを確認できない場合は、属性の位置に情報診断 `THAOT004` を出し、依存型のみを探索します。これは実装欠落を断定するエラーではありません。実装の提供元が登録するか、カスタム formatter を供給してください。

| 診断 | 意味 |
| --- | --- |
| THAOT001 | 登録が必要な型にアクセスできないため、包含型を `partial` にする必要がある |
| THAOT002 | 型の入れ子が 64 段、または展開後の型要素数が 4096 を超えた。型引数が再帰的に増えるモデルを確認する |
| THAOT003 | `TinyhandRegister` に開いたジェネリック型を指定している |
| THAOT004 | 明示した External 型の登録を外部へ委譲する。依存型探索は続行する（情報診断） |

## API の変更

ValueLink など別の Source Generator と併用する場合、各ジェネレーターは相手の生成結果を参照できません。そのため、生成予定の `Owner<T>.GoshujinClass` が一時的に未解決型になることがあります。静的登録ジェネレーターは、この未解決型と、生成ソースから名前で参照できない匿名型を登録対象から除外します。未解決の入れ子ジェネリック型も、型引数の置換中に組み立て直しません。

公開済み Tinyhand 0.144.0 のこの判定には不具合があり、通常のビルドでも不正な登録コードやジェネレーター例外が発生する場合がありました。現在のソースには除外処理が反映されています。未解決型・匿名型・ジェネリック補助メソッド・別ジェネレーターとの同時実行について回帰テストを追加しています。ソースの修正は公開済みパッケージには反映されないため、配布時は修正版パッケージへの依存更新が必要です。

- `GenericsResolver` と動的 formatter ファクトリーを削除しました。
- `SetFormatterGenerator` を利用していたローダーは、閉じた型を使う静的登録へ移行してください。この API の削除は上記の型判定の不具合とは別の変更です。
- `TinyhandTypeIdentifier.Register(Type)` / `Register(ReadOnlySpan<Type>)` の代わりに `Register<T>()` を使用します。生成された formatter と組み込み型は自動登録されます。
- 独自の `IStringConvertible<T>` パーサーを使う手動登録型は、制約を満たす閉じた型で `TinyhandTypeIdentifier.RegisterStringConvertible<T>()` を呼びます。
- カスタム辞書には、コンパイル時に選択したコンストラクターを呼ぶ static ファクトリーを渡します。公開された `(int capacity, IEqualityComparer<TKey> comparer)` があれば優先し、なければ公開された引数なしコンストラクターを使用します。後者では、その辞書型自身が比較子を決定します。
- `UntrustedData` での `object` キーの禁止、および非ジェネリック型・ExpandoObject・System.Type のサポート廃止は継続します。

## Processor とプラグイン

プラグイン DLL を実行時に検索・ロードする処理を削除しました。プラグインのプロジェクトを参照し、処理開始前に登録してください。

```csharp
TinyhandProcess.RegisterPlugin<MyProcessCore>("my process");
// TestPlugin の例: TinyhandProcessCore_Test.Register();
```

`TinyhandProcessor` は使用する DI サービスと logger を閉じた型で登録します。現在の依存パッケージ `Arc.Unit 0.45.0` の登録ヘルパーにはトリミング注釈が不足しており、発行時に IL2091 / IL2067 の警告が計 5 件残ります。使用するコンストラクターを明示的に保持し、コンソール・ファイル・両方・出力なしの各モード、および静的プラグインを Windows x64 の NativeAOT で検証しています。警告は抑制していません。

## 検証と最適化

```sh
dotnet test --project XUnitTest/XUnitTest.csproj
dotnet publish NativeAotTest/NativeAotTest.csproj -c Release -r win-x64
dotnet publish NativeAotProcessorTest/NativeAotProcessorTest.csproj -c Release -r win-x64
dotnet run --project ExternalRegistrationTest/ExternalRegistrationTest.csproj -p:PublishAot=false
dotnet publish ExternalRegistrationTest/ExternalRegistrationTest.csproj -c Release -r win-x64
```

`ExternalRegistrationTest` は ValueLink 0.118.3 と作業ツリーの Tinyhand を参照する結合テストです。未使用の External 宣言を含むビルド、既定名・カスタム名のジェネリック所有クラス、手書きの External 実装、カスタム formatter のシリアライズ・デシリアライズ・再構築・複製を検証します。発行した `ExternalRegistrationTest.exe --require-native` を実行すると、NativeAOT で動作していることも確認します。CI では通常実行と Windows / Linux のネイティブ実行を行います。

発行先の `NativeAotTest.exe` と `NativeAotProcessorTest.exe` を実行します。これらは JIT で実行すると失敗するため、`dotnet run` は使用しません。CI に Windows / Linux の発行・実行を追加しています。

`NativeAotTest` は Tinyhand アセンブリ全体をトリミング検証のルートとし、警告をエラー扱いにします。バイナリ・テキスト・LZ4・UntrustedData・閉じたジェネリックモデル・Union・private 型・型識別子・辞書ファクトリーを検証します。

formatter の取得は型ごとの静的キャッシュを使用し、型識別子の呼び出しは型ごとに一つの静的アダプターで処理します。ジェネリックな型識別子 API のボックス化、未登録識別子のキャッシュ追加、辞書生成のリフレクション引数配列をなくしました。`Memory<T>` / `ReadOnlyMemory<T>` / `ReadOnlySequence<T>` / `ArraySegment<T>` の複製では、中間配列を作らず結果配列へ複製します。回帰テストで通常の配列複製と同じアロケーション量になること、およびカスタム要素 formatter による深い複製が維持されることを確認しています。
