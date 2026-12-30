module SketchupLink
  # Keeps the registry in sync with the model when the user works in SketchUp directly.
  module Observers
    def self.safely(name)
      yield
    rescue StandardError => error
      trace = error.backtrace&.first(5)&.join("\n  ")
      puts "SketchUp Link observer #{name} failed: #{error.class}: #{error.message}\n  #{trace}"
    end
    # Opening/creating a model: rebuild the registry from the groups of the new model.
    class AppObserver < Sketchup::AppObserver
      def onNewModel(model)
        SketchupLink.attach_model(model)
      end

      def onOpenModel(model)
        SketchupLink.attach_model(model)
      end

      # macOS: switching between open documents.
      def onActivateModel(model)
        SketchupLink.attach_model(model)
      end
    end

    # Committed operation (move, rotate, edit, delete, our own commands): the IDs collected
    # during it become records for the server. Aborted operation: the IDs are dropped.
    # Ctrl+Z / Ctrl+Y: SketchUp restored groups and attributes; the registry is rebuilt and
    # objects that disappeared are queued as deleted (restored ones are queued by add).
    class ModelObserver < Sketchup::ModelObserver
      def onTransactionCommit(model)
        Observers.safely('onTransactionCommit') { SyncQueue.flush(model) }
      end

      def onTransactionAbort(_model)
        Observers.safely('onTransactionAbort') { SyncQueue.discard_pending }
      end

      def onTransactionUndo(model)
        Observers.safely('onTransactionUndo') { reload(model) }
      end

      def onTransactionRedo(model)
        Observers.safely('onTransactionRedo') { reload(model) }
      end

      private

      def reload(model)
        FaceHighlightOverlay.clear(model)
        registry = SketchupLink.object_registry
        before = registry.ids
        registry.reload_from_model(model)
        SyncQueue.deleted(before - registry.ids)
        SyncQueue.flush(model)
      end
    end

    # Attached to model.entities and to the entities of every PanelContainer group.
    class EntitiesObserver < Sketchup::EntitiesObserver
      # A group was changed: moved, rotated, scaled, its attributes or contents edited.
      def onElementModified(_entities, entity)
        return unless entity.is_a?(Sketchup::Group) && entity.valid?

        id = entity.get_attribute(DICT_NAME, 'id')
        SyncQueue.changed(id) if id && SketchupLink.object_registry.find(id)
      end

      # The user deleted a group: forget the Ruby object and queue the deletion.
      def onElementRemoved(_entities, entity_id)
        Observers.safely('onElementRemoved') do
          SyncQueue.deleted(SketchupLink.object_registry.forget_entity(entity_id))
        end
      end

      # The user copied a group (Ctrl+C/V, Move+Ctrl): register the copy with a new ID.
      def onElementAdded(entities, entity)
        return unless entity.is_a?(Sketchup::Group)

        Observers.safely('onElementAdded') do
          SketchupLink.object_registry.import_entity(entity, entities)
        end
      end
    end

    # Attached to model.selection. Notifies the C# server when the user selects or
    # deselects a Panel or PanelContainer in SketchUp so the WebUI tree stays in sync.
    class SelectionObserver < Sketchup::SelectionObserver
      def onSelectionBulkChange(selection)
        notify(selection)
      end

      def onSelectionAdded(selection, _entity)
        notify(selection)
      end

      def onSelectionRemoved(selection, _entity)
        notify(selection)
      end

      def onSelectionCleared(selection)
        notify(selection)
      end

      private

      def notify(selection)
        Observers.safely('SelectionObserver') do
          FaceHighlightOverlay.on_selection_changed(selection&.model || Sketchup.active_model)
          SelectionNotifier.schedule
        end
      end
    end
  end
end
