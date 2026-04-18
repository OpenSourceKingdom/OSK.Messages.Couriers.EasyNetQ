
using EasyNetQ;
using Microsoft.Extensions.Logging;
using OSK.Messages.Abstractions;
using OSK.Messages.Couriers.EasyNetQ.Models;
using OSK.Messages.Messaging.Ports;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using IMessage = OSK.Messages.Abstractions.IMessage;

namespace OSK.Messages.Couriers.EasyNetQ.Internal.Services;

internal partial class EasyNetQDeliveryPipeline<TMessage>(string subscriberId, IEnumerable<Action<ISubscriptionConfiguration>> configurators, IBus bus, IMessageCenter messageCenter,
    ILogger<EasyNetQDeliveryPipeline<TMessage>> logger) : IMessageDeliveryPipeline
    where TMessage : IMessage
{
    #region Variables

    private IDisposable? _subscription;

    #endregion

    #region IMessageDeliveryService

    public string Id => subscriberId;

    public CourierName CourierName => EasyNetQCourierDescriptor.EasyNetQ;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_subscription != null)
        {
            return;
        }

        try
        {
            _subscription = bus.PubSub.SubscribeAsync<TMessage>(
                subscriberId,
                async (msg, ct) =>
                {
                    try
                    {
                        await messageCenter.ReceiveAsync(msg, ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        LogPipelineMessageProcessingCancelledOperation(logger, typeof(TMessage).FullName);
                    }
                    catch (Exception ex)
                    {
                        LogPipelineMessageProcessingException(logger, typeof(TMessage).FullName, ex);

                        // Better implement retry policy here instead of just swallowing the exception and losing the message
                    }
                }, BuildConfigurator(configurators));
        }
        catch (Exception ex)
        {
            LogPipelineStartupError(logger, typeof(TMessage).FullName, ex);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            _subscription?.Dispose();
        }
        catch (Exception ex)
        {
            LogPipelineStopError(logger, typeof(TMessage).FullName, ex);
        }
        finally
        {
            _subscription = null;
        }

        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _subscription?.Dispose();
        _subscription = null;
    }

    #endregion

    #region Helpers

    private Action<ISubscriptionConfiguration> BuildConfigurator(IEnumerable<Action<ISubscriptionConfiguration>> subscriptionConfigurators)
        => cfg =>
        {
            foreach (var configure in subscriptionConfigurators)
            {
                configure?.Invoke(cfg);
            }
        };

    #endregion

    #region Logging

    [LoggerMessage(eventId: 1, level: LogLevel.Error, "There was an error starting the EasyNetQPipeline for message type '{messageTypeName}'.")]
    private static partial void LogPipelineStartupError(ILogger logger, string messageTypeName, Exception ex);

    [LoggerMessage(eventId: 2, level: LogLevel.Error, "There was an error stopping the EasyNetQPipeline for message type '{messageTypeName}'.")]
    private static partial void LogPipelineStopError(ILogger logger, string messageTypeName, Exception ex);

    [LoggerMessage(eventId: 3, level: LogLevel.Information, "The operation to process the message type '{messageTypeName}' was cancelled.")]
    private static partial void LogPipelineMessageProcessingCancelledOperation(ILogger logger, string messageTypeName);

    [LoggerMessage(eventId: 4, level: LogLevel.Error, "There was an error processing the message type '{messageTypeName}'.")]
    private static partial void LogPipelineMessageProcessingException(ILogger logger, string messageTypeName, Exception ex);

    #endregion
}
