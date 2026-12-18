namespace Frends.IBMDB2.ExecuteQuery
{
    using System;
    using System.ComponentModel;
    using System.Data;
    using System.Runtime.CompilerServices;
    using System.Threading;
    using System.Threading.Tasks;
    using Frends.IBMDB2.ExecuteQuery.Definitions;
    using Frends.IBMDB2.ExecuteQuery.Helpers;
    using IBM.Data.Db2;
    using Newtonsoft.Json.Linq;

    /// <summary>
    /// Main class of the Task.
    /// </summary>
    public static class IBMDB2
    {
        /// <summary>
        /// Frends Task for executing queries in IBMDB2.
        /// [Documentation](https://tasks.frends.com/tasks/frends-tasks/Frends.IBMDB2.ExecuteQuery).
        /// </summary>
        /// <param name="input">Input parameters.</param>
        /// <param name="options">Options parameters.</param>
        /// <param name="cancellationToken">Cancellation token given by Frends.</param>
        /// <returns>Object { bool Success, int RecordsAffected, object Error { string Message, Exception AdditionalInfo }, dynamic Data }.</returns>
        public static async Task<Result> ExecuteQuery(
            [PropertyTab] Input input,
            [PropertyTab] Options options,
            CancellationToken cancellationToken)
        {
            try
            {
                DriverLoader.Initialize();
                return await ExecuteQueryInternal(input, options, cancellationToken);
            }
            catch (Exception ex)
            {
                return ex.Handle(options);
            }
        }

        // Kept separate so the Db2 types are not resolved before DriverLoader has registered the assembly resolver.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static async Task<Result> ExecuteQueryInternal(
            Input input,
            Options options,
            CancellationToken cancellationToken)
        {
            try
            {
                using var connection = new DB2Connection(input.ConnectionString);
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText = input.Query;

                if (input.Parameters != null)
                {
                    foreach (var parameter in input.Parameters)
                    {
                        if (parameter.DataType is DataTypes.Auto)
                        {
                            command.Parameters.Add(
                                parameterName: parameter.Name,
                                value: parameter.Value);
                        }
                        else
                        {
                            var dbType = (DB2Type)Enum.Parse(typeof(DB2Type), parameter.DataType.ToString());
                            var commandParameter = command.Parameters.Add(parameter.Name, dbType);
                            commandParameter.Value = parameter.Value;
                        }
                    }
                }

                if (options.SqlTransactionIsolationLevel is TransactionIsolationLevel.None)
                    return await ExecuteHandler(input, command, cancellationToken);

                using var transaction = connection.BeginTransaction(GetIsolationLevel(options));
                command.Transaction = transaction;
                return await ExecuteHandler(input, command, cancellationToken);
            }
            catch (Exception ex)
            {
                return ex.Handle(options);
            }
        }

        private static async Task<Result> ExecuteHandler(
            Input input,
            DB2Command command,
            CancellationToken cancellationToken)
        {
            Result result;
            object dataObject;
            dynamic dataReader = null;
            var table = new DataTable();

            try
            {
                switch (input.ExecuteType)
                {
                    case ExecuteType.Auto:
                        if (input.Query.ToLower().StartsWith("select"))
                        {
                            dataReader = command.ExecuteReader();
                            table.Load(dataReader);
                            result = new Result
                            {
                                Success = true,
                                RecordsAffected = dataReader.RecordsAffected,
                                Data = JToken.FromObject(table),
                            };
                            dataReader.Close();
                            break;
                        }

                        dataObject = command.ExecuteNonQuery();
                        result = new Result
                        {
                            Success = true,
                            RecordsAffected = (int)dataObject,
                            Data = JToken.FromObject(new { AffectedRows = dataObject }),
                        };
                        break;
                    case ExecuteType.ExecuteReader:
                        dataReader = command.ExecuteReader();
                        table.Load(dataReader);
                        result = new Result
                        {
                            Success = true,
                            RecordsAffected = dataReader.RecordsAffected,
                            Data = JToken.FromObject(table),
                        };
                        dataReader.Close();
                        break;
                    case ExecuteType.NonQuery:
                        dataObject = command.ExecuteNonQuery();
                        result = new Result
                        {
                            Success = true,
                            RecordsAffected = (int)dataObject,
                            Data = JToken.FromObject(new { AffectedRows = dataObject }),
                        };
                        break;
                    case ExecuteType.Scalar:
                        dataObject = command.ExecuteScalar();
                        result = new Result
                        {
                            Success = true,
                            RecordsAffected = (int)dataObject,
                            Data = JToken.FromObject(new { AffectedRows = dataObject }),
                        };
                        break;
                    default:
                        throw new NotSupportedException();
                }

                if (command.Transaction != null)
                    await command.Transaction.CommitAsync(cancellationToken);

                return result;
            }
            catch (Exception)
            {
                if (dataReader != null && !dataReader.IsClosed)
                    await dataReader.CloseAsync();

                if (command.Transaction is not null)
                {
                    await command.Transaction.RollbackAsync(cancellationToken);
                }

                throw;
            }
        }

        private static IsolationLevel GetIsolationLevel(Options options)
        {
            return options.SqlTransactionIsolationLevel switch
            {
                TransactionIsolationLevel.Unspecified => IsolationLevel.Unspecified,
                TransactionIsolationLevel.ReadUncommitted => IsolationLevel.ReadUncommitted,
                TransactionIsolationLevel.ReadCommitted => IsolationLevel.ReadCommitted,
                TransactionIsolationLevel.RepeatableRead => IsolationLevel.RepeatableRead,
                TransactionIsolationLevel.Serializable => IsolationLevel.Serializable,
                TransactionIsolationLevel.Snapshot => IsolationLevel.Snapshot,
                _ => IsolationLevel.ReadCommitted,
            };
        }
    }
}
