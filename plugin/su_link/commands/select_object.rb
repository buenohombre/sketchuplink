require_relative 'base'

module SketchupLink
  module Commands
    # Selects a PanelContainer or a panel in SketchUp (clicked in the web page). Containers
    # around a nested object are opened for editing, so the object itself is selected.
    class SelectObject < Base
      def execute(request)
        require_keys(request, %w[command id session_token])
        authenticate(request)

        model = Sketchup.active_model
        object = SketchupLink.object_registry.find(request['id'])
        group = object&.entity(model)
        unless group
          raise ArgumentError, "Object #{request['id']} is not in the SketchUp model. Load the project first."
        end

        set_edit_context(model, object.ancestors.map { |container| container.entity(model) })
        model.selection.clear
        model.selection.add(group)
        response('select_object', id: object.id)
      end

      private

      # Model#active_path= exists since SketchUp 2020.1.
      def set_edit_context(model, path)
        return unless model.respond_to?(:active_path=)
        return if path.any?(&:nil?)

        target = path.empty? ? nil : path
        model.active_path = target unless model.active_path == target
      end
    end
  end
end
