using Npgsql;

namespace MatMonkey.Web.Pages.Scripts;

public class CreateScriptModel(NpgsqlDataSource db) : CreateToolModel(db)
{
    public override bool IsScript => true;
}
